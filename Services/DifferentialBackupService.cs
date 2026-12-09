using System.Security.Cryptography;
using System.Text.Json;

namespace YBackup.Services;

public static class DifferentialBackupService
{
    private sealed record ManifestEntry(string RelativePath, long Length, DateTime LastWriteUtc, string Sha256, int SourceIndex = 0, string? SourceRelativePath = null);
    private sealed record Manifest(string BackupId, string Kind, string? Parent, DateTime CreatedUtc, List<ManifestEntry> Files, List<string>? DeletedPaths = null);
    private sealed record State(string BackupId, string Kind, string? Parent, List<ManifestEntry> Files);

    public static bool IsManagedArchive(string path) => ReadManifest(path) is not null;

    public static string? GetKind(string path) => ReadManifest(path)?.Kind;

    public static bool IsFullArchive(string path) => ReadManifest(path)?.Kind == "full";
    public static IReadOnlyList<string> GetFiles(string path)
    {
        var manifest = ReadManifest(path);
        if (manifest is null) return [];
        return manifest.Files.Select(item => item.RelativePath).OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToArray();
    }
    public static string? GetBackupId(string path) => ReadManifest(path)?.BackupId;
    public static string? GetParentId(string path) => ReadManifest(path)?.Parent;
    public static string? GetStateBackupId(string path)
    {
        try { return JsonSerializer.Deserialize<State>(File.ReadAllText(path))?.BackupId; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public static bool IsDifferentialArchive(string path)
    {
        try
        {
            using var archive = System.IO.Compression.ZipFile.OpenRead(path);
            return archive.GetEntry(".ybackup/manifest.json") is not null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return false; }
    }

    public static IReadOnlyList<string> FindRestoreChain(string archivePath)
    {
        var target = ReadManifest(archivePath) ?? throw new InvalidDataException("No se encontró el manifiesto YBackup.");
        var chain = new List<string> { archivePath };
        var current = target;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { target.BackupId };
        while (current.Kind != "full")
        {
            if (string.IsNullOrWhiteSpace(current.Parent) || !seen.Add(current.Parent))
                throw new InvalidDataException("La cadena de copias está incompleta o contiene una referencia circular.");
            var parent = FindArchiveForId(Path.GetDirectoryName(archivePath)!, current.Parent);
            if (parent is null) throw new FileNotFoundException("Falta una copia anterior necesaria para reconstruir esta cadena. Conserva la copia completa y todas las incrementales posteriores.");
            var parentManifest = ReadManifest(parent) ?? throw new InvalidDataException("El manifiesto de una copia anterior no es válido.");
            if (current.Kind == "differential" && parentManifest.Kind != "full")
                throw new InvalidDataException("El diferencial no apunta a una copia completa válida.");
            chain.Add(parent);
            current = parentManifest;
        }
        chain.Reverse();
        return chain;
    }

    public static async Task<OperationResult> RestoreAsync(string archivePath, string destination, IReadOnlySet<string>? selectedFiles, CancellationToken ct)
    {
        try
        {
            Directory.CreateDirectory(destination);
            foreach (var chainArchive in FindRestoreChain(archivePath))
            {
                var manifest = ReadManifest(chainArchive) ?? throw new InvalidDataException("El manifiesto de una copia de la cadena no es válido.");
                if (manifest.Kind == "incremental" && selectedFiles is null)
                    foreach (var deleted in manifest.DeletedPaths ?? [])
                    {
                        ct.ThrowIfCancellationRequested();
                        var deletedPath = BackupService.SafeDestinationPath(destination, deleted);
                        if (File.Exists(deletedPath)) File.Delete(deletedPath);
                    }
                await RestoreArchiveEntriesAsync(chainArchive, destination, selectedFiles, ct);
            }
            return new(true, $"Copia reconstruida en:\n{Path.GetFullPath(destination)}");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            ActivityLog.Add($"Error al restaurar la cadena de copias: {ex.Message}", "Error", "Restauración", archivePath);
            return new(false, $"No se pudo reconstruir la copia.\n{ex.Message}");
        }
    }

    private static string? ReadBackupId(string path)
    {
        try
        {
            using var archive = System.IO.Compression.ZipFile.OpenRead(path);
            var entry = archive.GetEntry(".ybackup/manifest.json");
            if (entry is null) return null;
            using var reader = new StreamReader(entry.Open());
            return JsonSerializer.Deserialize<Manifest>(reader.ReadToEnd())?.BackupId;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException) { return null; }
    }

    private static string KindLabel(string kind) => kind switch { "full" => "completa", "incremental" => "incremental", _ => "diferencial" };

    private static Manifest? ReadManifest(string path)
    {
        try
        {
            using var archive = System.IO.Compression.ZipFile.OpenRead(path);
            var entry = archive.GetEntry(".ybackup/manifest.json");
            if (entry is null) return null;
            using var reader = new StreamReader(entry.Open());
            return JsonSerializer.Deserialize<Manifest>(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException) { return null; }
    }

    private static async Task<OperationResult> RestoreArchiveEntriesAsync(string path, string destination, IReadOnlySet<string>? selectedFiles, CancellationToken ct)
    {
        using var archive = System.IO.Compression.ZipFile.OpenRead(path);
        foreach (var entry in archive.Entries.Where(item => !item.FullName.StartsWith(".ybackup/", StringComparison.Ordinal)))
        {
            ct.ThrowIfCancellationRequested();
            if (selectedFiles is not null && !selectedFiles.Contains(entry.FullName)) continue;
            var output = BackupService.SafeDestinationPath(destination, entry.FullName);
            if (entry.FullName.EndsWith('/')) { Directory.CreateDirectory(output); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            var temp = output + ".ybackup-tmp";
            try
            {
                await using (var input = entry.Open())
                await using (var target = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 131072, useAsync: true))
                    await input.CopyToAsync(target, 131072, ct);
                File.Move(temp, output, overwrite: true);
            }
            finally { try { File.Delete(temp); } catch (IOException) { } }
        }
        return new(true, "OK");
    }

    public static async Task<OperationResult> CreateAsync(BackupRequest request, Action<string>? progress, CancellationToken ct)
    {
        if (request.DatabaseEngine != DatabaseEngine.None) return new(false, "Las copias incrementales y diferenciales solo están disponibles para archivos y carpetas; selecciona completa para una base de datos.");
        var sources = request.Sources.Count > 0 ? request.Sources.ToArray() : string.IsNullOrWhiteSpace(request.SourceLocation) ? [] : [request.SourceLocation];
        if (sources.Length == 0) return new(false, "Selecciona al menos un origen para la copia.");
        if (request.Compression == CompressionKind.None) return new(false, "Las copias diferenciales necesitan el formato ZIP para almacenar el manifiesto y los cambios.");
        if (request.Password is not null) return new(false, "El formato diferencial cifrado todavía no está disponible. Quita el cifrado o selecciona copia completa.");

        var name = string.Concat(request.Name.Split(Path.GetInvalidFileNameChars())).Trim();
        if (string.IsNullOrWhiteSpace(name)) name = "Copia";
        var destination = Path.GetFullPath(request.Destination);
        Directory.CreateDirectory(destination);
        var stateGuard = StateGuards.GetOrAdd(Path.Combine(destination, name), _ => new SemaphoreSlim(1, 1));
        await stateGuard.WaitAsync(ct);
        try
        {
            var statePath = Path.Combine(destination, $".{name}.ybackup-state.json");
            var prior = LoadState(statePath);
            if (prior is not null && !File.Exists(FindArchiveForId(destination, prior.BackupId))) prior = null;
            if (prior is { Kind: "differential" } && FindRestoreBase(destination, prior) is null) prior = null;
            if (request.Kind != BackupKind.Full && (prior is null || FindRestoreBase(destination, prior) is null))
                return new(false, $"No hay una cadena de copia completa válida. Crea una copia completa nueva antes de continuar con {(request.Kind == BackupKind.Incremental ? "incrementales" : "diferenciales")}.");
            var issues = new List<BackupFileIssue>();
            var snapshot = await SnapshotAsync(sources, request, issues, progress, ct);
            var full = prior is null || request.Kind == BackupKind.Full;
            var priorArchive = full ? null : FindArchiveForId(destination, prior!.BackupId);
            var restoreBase = full ? null : FindRestoreBase(destination, prior!);
            var parent = full ? null : request.Kind == BackupKind.Incremental ? prior!.BackupId : GetBackupId(restoreBase!);
            var comparison = full ? null : LoadManifest(request.Kind == BackupKind.Incremental ? priorArchive : restoreBase);
            if (!full && comparison is null) return new(false, "No se encuentra la copia base necesaria. Crea una copia completa nueva.");
            if (!full && request.Kind == BackupKind.Differential && issues.Count == 0)
            {
                var deletedFromBase = comparison!.Files.Select(item => item.RelativePath).Except(snapshot.Keys, StringComparer.OrdinalIgnoreCase).ToArray();
                if (deletedFromBase.Length > 0) return new(false, $"La copia diferencial detectó {deletedFromBase.Length} archivos eliminados desde la base. Crea una copia completa para mantener una restauración exacta.");
            }
            var comparisonFiles = comparison?.Files.ToDictionary(f => f.RelativePath, StringComparer.OrdinalIgnoreCase) ?? new Dictionary<string, ManifestEntry>(StringComparer.OrdinalIgnoreCase);
            if (issues.Count > 0)
                foreach (var previous in comparisonFiles.Values)
                    snapshot.TryAdd(previous.RelativePath, previous);
            var current = full ? snapshot.Values.ToList() : snapshot.Values.Where(item => !comparisonFiles.TryGetValue(item.RelativePath, out var previous) || previous.Sha256 != item.Sha256).ToList();
            var staged = new List<(ManifestEntry Item, string Path)>();
            try
            {
                foreach (var item in current)
                {
                    ct.ThrowIfCancellationRequested();
                    var sourcePath = ResolveSourcePath(sources, item);
                    var stagePath = await BackupFileErrors.StageAsync(sourcePath, destination, issues, ct);
                    if (stagePath is null)
                    {
                        if (comparisonFiles.TryGetValue(item.RelativePath, out var previous)) snapshot[item.RelativePath] = previous;
                        else snapshot.Remove(item.RelativePath);
                        continue;
                    }
                    await using var stagedInput = File.OpenRead(stagePath);
                    var stagedHash = Convert.ToHexString(await SHA256.HashDataAsync(stagedInput, ct));
                    var stagedItem = item with { Length = stagedInput.Length, Sha256 = stagedHash };
                    snapshot[item.RelativePath] = stagedItem;
                    staged.Add((stagedItem, stagePath));
                }
            }
            catch { foreach (var (_, stagePath) in staged) BackupFileErrors.TryDelete(stagePath); throw; }
            current = staged.Select(item => item.Item).ToList();
            if (full && current.Count == 0 && issues.Count > 0)
            {
                foreach (var (_, stagePath) in staged) BackupFileErrors.TryDelete(stagePath);
                return new(false, "No se pudo copiar ningún archivo." + BackupFileErrors.Describe(issues)) { FileIssues = issues };
            }
            var deletedPaths = request.Kind == BackupKind.Incremental && issues.Count == 0
                ? comparisonFiles.Keys.Except(snapshot.Keys, StringComparer.OrdinalIgnoreCase).ToList()
                : [];
            var id = $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}";
            var kind = full ? "full" : request.Kind == BackupKind.Incremental ? "incremental" : "differential";
            var suffix = kind switch { "full" => "full", "incremental" => "inc", _ => "diff" };
            var output = Path.Combine(destination, $"{name}-{suffix}-{id}.zip");
            var manifestEntry = new Manifest(id, kind, parent, DateTime.UtcNow, snapshot.Values.ToList(), deletedPaths);
            try
            {
                await using (var stream = File.Create(output))
                using (var archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create))
                {
                    var meta = archive.CreateEntry(".ybackup/manifest.json");
                    await using (var entry = meta.Open()) await JsonSerializer.SerializeAsync(entry, manifestEntry, cancellationToken: ct);
                    foreach (var (item, stagedPath) in staged)
                    {
                        ct.ThrowIfCancellationRequested();
                        var entry = archive.CreateEntry(item.RelativePath, request.Level == CompressionLevel.Fast ? System.IO.Compression.CompressionLevel.Fastest : System.IO.Compression.CompressionLevel.Optimal);
                        await using var target = entry.Open();
                        await using var input = new FileStream(stagedPath, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, useAsync: true);
                        await input.CopyToAsync(target, 131072, ct);
                        progress?.Invoke($"Guardando cambio: {item.RelativePath}");
                    }
                }
                var stateTemp = statePath + $".{Guid.NewGuid():N}.tmp";
                try
                {
                    await File.WriteAllTextAsync(stateTemp, JsonSerializer.Serialize(new State(id, kind, parent, snapshot.Values.ToList()), new JsonSerializerOptions { WriteIndented = true }), ct);
                    File.Move(stateTemp, statePath, overwrite: true);
                }
                finally { try { File.Delete(stateTemp); } catch (IOException) { } }
                ActivityLog.Add($"Copia {KindLabel(kind)} «{request.Name}» creada con {current.Count} archivos y {deletedPaths.Count} eliminaciones." +
                    (issues.Count > 0 ? $" Se omitieron {issues.Count} archivos o carpetas." : ""),
                    issues.Count > 0 ? "Error" : "Información", "Copia", output);
                if (issues.Count == 0) BackupService.ApplyRetention(destination, name, request.RetentionCount);
                return new(true, $"Copia {KindLabel(kind)} guardada en:\n{output}\nArchivos incluidos: {current.Count}" +
                    (issues.Count > 0 ? "\nLa retención se ha pospuesto para conservar copias anteriores completas." : "") +
                    BackupFileErrors.Describe(issues), output, current.Count) { FileIssues = issues };
            }
            catch (OperationCanceledException)
            {
                try { File.Delete(output); } catch (IOException) { }
                throw;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
            {
                try { File.Delete(output); } catch (IOException) { }
                return new(false, $"Error en copia {KindLabel(kind).ToLowerInvariant()}: {ex.Message}");
            }
            finally { foreach (var (_, stagePath) in staged) BackupFileErrors.TryDelete(stagePath); }
        }
        finally { stateGuard.Release(); }
    }

    private static async Task<Dictionary<string, ManifestEntry>> SnapshotAsync(IReadOnlyList<string> sources, BackupRequest request, List<BackupFileIssue> issues, Action<string>? progress, CancellationToken ct)
    {
        var result = new Dictionary<string, ManifestEntry>(StringComparer.OrdinalIgnoreCase);
        for (var sourceIndex = 0; sourceIndex < sources.Count; sourceIndex++)
        {
            var source = sources[sourceIndex];
            var isDirectory = Directory.Exists(source);
            var root = isDirectory ? Path.GetFullPath(source) : Path.GetDirectoryName(Path.GetFullPath(source))!;
            var paths = File.Exists(source) ? new[] { source } : BackupService.EnumerateSourceFiles(source, request.Destination, BackupService.IsRecursiveSource(request, source), (path, ex) => BackupFileErrors.Add(issues, path, ex)).ToArray();
            foreach (var path in paths)
            {
                ct.ThrowIfCancellationRequested();
                var sourceRelative = File.Exists(source) ? Path.GetFileName(source) : Path.GetRelativePath(root, path).Replace('\\', '/');
                var relative = BackupService.ArchiveEntryPath(sources, sourceIndex, sourceRelative, isDirectory, source);
                progress?.Invoke($"Analizando {relative}…");
                try
                {
                    await using var stream = File.OpenRead(path);
                    var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct));
                    var info = new FileInfo(path);
                    result[relative] = new(relative, info.Length, info.LastWriteTimeUtc, hash, sourceIndex, sourceRelative);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) when (BackupFileErrors.IsFileError(ex)) { BackupFileErrors.Add(issues, path, ex); }
            }
        }
        return result;
    }

    private static string ResolveSourcePath(IReadOnlyList<string> sources, ManifestEntry entry)
    {
        if (string.IsNullOrEmpty(entry.SourceRelativePath))
        {
            var legacySource = sources.FirstOrDefault() ?? throw new FileNotFoundException("No se encontró el origen diferencial.");
            return Directory.Exists(legacySource) ? Path.Combine(legacySource, entry.RelativePath.Replace('/', Path.DirectorySeparatorChar)) : legacySource;
        }
        if (entry.SourceIndex < 0 || entry.SourceIndex >= sources.Count) throw new InvalidDataException("El manifiesto hace referencia a un origen que ya no existe en la tarea.");
        var source = sources[entry.SourceIndex];
        return File.Exists(source) ? source : Path.Combine(source, entry.SourceRelativePath.Replace('/', Path.DirectorySeparatorChar));
    }

    private static State? LoadState(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<State>(File.ReadAllText(path)) : null; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    private static State? LoadManifest(string? path)
    {
        if (path is null) return null;
        var manifest = ReadManifest(path);
        return manifest is null ? null : new State(manifest.BackupId, manifest.Kind, manifest.Parent, manifest.Files);
    }

    private static string? FindArchiveForId(string destination, string id) =>
        Directory.EnumerateFiles(destination, "*.zip").FirstOrDefault(path => GetBackupId(path) == id);

    private static string? FindRestoreBase(string destination, State state)
    {
        var archive = FindArchiveForId(destination, state.BackupId);
        if (archive is null) return null;
        try { return FindRestoreChain(archive).FirstOrDefault(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> StateGuards = new(StringComparer.OrdinalIgnoreCase);
}
