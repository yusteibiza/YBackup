using System.Security.Cryptography;
using System.Text.Json;

namespace YBackup.Services;

public static class DifferentialBackupService
{
    private sealed record ManifestEntry(string RelativePath, long Length, DateTime LastWriteUtc, string Sha256);
    private sealed record Manifest(string BackupId, string Kind, string? Parent, DateTime CreatedUtc, List<ManifestEntry> Files);
    private sealed record State(string BackupId, string Kind, string? Parent, List<ManifestEntry> Files);

    public static bool IsManagedArchive(string path) => ReadManifest(path) is not null;

    public static string? GetKind(string path) => ReadManifest(path)?.Kind;

    public static bool IsFullArchive(string path) => ReadManifest(path)?.Kind == "full";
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
        if (target.Kind == "full") return new[] { archivePath };
        var prefix = Path.GetFileName(archivePath).Split("-diff-", StringSplitOptions.None)[0] + "-full-";
        var full = Directory.EnumerateFiles(Path.GetDirectoryName(archivePath)!, "*.zip")
            .FirstOrDefault(candidate => IsFullArchive(candidate) && ReadBackupId(candidate) == target.Parent && Path.GetFileName(candidate).StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        if (full is null) throw new FileNotFoundException("No se encontró la copia completa base necesaria para este diferencial.");
        return new[] { full, archivePath };
    }

    public static async Task<OperationResult> RestoreAsync(string archivePath, string destination, IReadOnlySet<string>? selectedFiles, CancellationToken ct)
    {
        try
        {
            using var archive = System.IO.Compression.ZipFile.OpenRead(archivePath);
            var manifestEntry = archive.GetEntry(".ybackup/manifest.json") ?? throw new InvalidDataException("Falta el manifiesto de la copia diferencial.");
            Manifest manifest;
            await using (var stream = manifestEntry.Open()) manifest = await JsonSerializer.DeserializeAsync<Manifest>(stream, cancellationToken: ct) ?? throw new InvalidDataException("El manifiesto no es válido.");
            Directory.CreateDirectory(destination);
            if (manifest.Kind == "differential")
            {
                var full = FindRestoreChain(archivePath)[0];
                var baseManifest = ReadManifest(full);
                var baseFiles = baseManifest?.Files.Select(item => item.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var latest = FindRestoreChain(archivePath).Select(ReadManifest).LastOrDefault(item => item is not null);
                var targetFiles = manifest.Files.Select(item => item.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var targetSet = selectedFiles ?? latest?.Files.Select(item => item.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? targetFiles;
                if (selectedFiles is null)
                {
                    var sourceFiles = baseManifest?.Files.Select(item => item.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? baseFiles;
                    foreach (var oldFile in sourceFiles.Where(item => !targetSet.Contains(item) && !IsBackupArtifact(destination, BackupService.SafeDestinationPath(destination, item))))
                    {
                        var outputPath = BackupService.SafeDestinationPath(destination, oldFile);
                        if (File.Exists(outputPath)) File.Delete(outputPath);
                    }
                    var targetDirectories = targetSet.SelectMany(path => Ancestors(path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    foreach (var directory in Directory.EnumerateDirectories(destination, "*", SearchOption.AllDirectories).OrderByDescending(path => path.Length))
                    {
                        if (IsBackupArtifact(destination, directory)) continue;
                        var relative = Path.GetRelativePath(destination, directory).Replace('\\', '/');
                        if (!targetDirectories.Contains(relative) && !Directory.EnumerateFileSystemEntries(directory).Any(IsBackupArtifact))
                            Directory.Delete(directory, recursive: true);
                    }
                }
                    await RestoreArchiveEntriesAsync(full, destination, null, ct);
            }
            await RestoreArchiveEntriesAsync(archivePath, destination, manifest.Kind == "differential" ? null : selectedFiles, ct);
            ActivityLog.Add($"Copia {(manifest.Kind == "full" ? "completa" : "diferencial")} restaurada.", "Información", "Restauración", destination);
            return new(true, $"Copia reconstruida en:\n{Path.GetFullPath(destination)}");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            ActivityLog.Add($"Error al restaurar diferencial: {ex.Message}", "Error", "Restauración", archivePath);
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
        if (request.DatabaseEngine != DatabaseEngine.None) return new(false, "Las copias diferenciales de bases de datos aún no están disponibles; selecciona completa para una base de datos.");
        var source = request.Sources.FirstOrDefault() ?? request.SourceLocation;
        if (string.IsNullOrWhiteSpace(source) || (!File.Exists(source) && !Directory.Exists(source))) return new(false, "El origen diferencial no existe.");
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
            if (request.Kind == BackupKind.Differential && (prior is null || FindRestoreBase(destination, prior) is null))
                return new(false, "La copia completa base ya no está disponible. Crea una copia completa nueva antes de continuar con diferenciales.");
            var snapshot = await SnapshotAsync(source, progress, ct);
            var full = prior is null || request.Kind == BackupKind.Full;
            var parent = full ? null : FindRestoreChain(FindArchiveForId(destination, prior!.BackupId)!)[0] is { } baseArchive ? GetBackupId(baseArchive) : null;
            var fullBase = full ? null : LoadManifest(FindRestoreBase(destination, prior!));
            if (!full && fullBase is null) return new(false, "No se encuentra la copia completa base. Crea una copia completa nueva.");
            if (!full)
            {
                var deletedFromBase = fullBase!.Files.Select(item => item.RelativePath).Except(snapshot.Keys, StringComparer.OrdinalIgnoreCase).ToArray();
                if (deletedFromBase.Length > 0) return new(false, $"La copia diferencial detectó {deletedFromBase.Length} archivos eliminados desde la base. Crea una copia completa para mantener una restauración exacta.");
            }
            var priorFullFiles = fullBase?.Files.ToDictionary(f => f.RelativePath, StringComparer.OrdinalIgnoreCase) ?? new Dictionary<string, ManifestEntry>(StringComparer.OrdinalIgnoreCase);
            var current = full ? snapshot.Values.ToList() : snapshot.Values.Where(item => !priorFullFiles.TryGetValue(item.RelativePath, out var previous) || previous.Sha256 != item.Sha256).ToList();
            var id = $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}";
            var output = Path.Combine(destination, $"{name}-{(full ? "full" : "diff")}-{id}.zip");
            var manifestEntry = new Manifest(id, full ? "full" : "differential", parent, DateTime.UtcNow, full ? snapshot.Values.ToList() : current);
            try
            {
                await using (var stream = File.Create(output))
                using (var archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create))
                {
                    var meta = archive.CreateEntry(".ybackup/manifest.json");
                    await using (var entry = meta.Open()) await JsonSerializer.SerializeAsync(entry, manifestEntry, cancellationToken: ct);
                    foreach (var item in current)
                    {
                        ct.ThrowIfCancellationRequested();
                        var path = Directory.Exists(source) ? Path.Combine(source, item.RelativePath.Replace('/', Path.DirectorySeparatorChar)) : source;
                        if (!File.Exists(path)) continue;
                        var entry = archive.CreateEntry(item.RelativePath, request.Level == CompressionLevel.Fast ? System.IO.Compression.CompressionLevel.Fastest : System.IO.Compression.CompressionLevel.Optimal);
                        await using var target = entry.Open();
                        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, useAsync: true);
                        await input.CopyToAsync(target, 131072, ct);
                        progress?.Invoke($"Guardando cambio: {item.RelativePath}");
                    }
                }
                await File.WriteAllTextAsync(statePath, JsonSerializer.Serialize(new State(id, full ? "full" : "differential", parent, snapshot.Values.ToList()), new JsonSerializerOptions { WriteIndented = true }), ct);
                ActivityLog.Add($"Copia {(full ? "completa" : "diferencial")} «{request.Name}» creada con {current.Count} archivos.", path: output);
                BackupService.ApplyRetention(destination, name, request.RetentionCount);
                return new(true, $"Copia {(full ? "completa" : "diferencial")} guardada en:\n{output}\nArchivos incluidos: {current.Count}", output);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
            {
                try { File.Delete(output); } catch (IOException) { }
                return new(false, $"Error en copia diferencial: {ex.Message}");
            }
        }
        finally { stateGuard.Release(); }
    }

    private static async Task<Dictionary<string, ManifestEntry>> SnapshotAsync(string source, Action<string>? progress, CancellationToken ct)
    {
        var root = Directory.Exists(source) ? Path.GetFullPath(source) : Path.GetDirectoryName(Path.GetFullPath(source))!;
        var paths = File.Exists(source) ? new[] { source } : Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).ToArray();
        var result = new Dictionary<string, ManifestEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            ct.ThrowIfCancellationRequested();
            var relative = File.Exists(source) ? Path.GetFileName(source) : Path.GetRelativePath(root, path).Replace('\\', '/');
            progress?.Invoke($"Analizando {relative}…");
            await using var stream = File.OpenRead(path);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct));
            var info = new FileInfo(path);
            result[relative] = new(relative, info.Length, info.LastWriteTimeUtc, hash);
        }
        return result;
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

    private static bool IsBackupArtifact(string destination, string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetFullPath(destination).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (string.Equals(full.TrimEnd(Path.DirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) return true;
        if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            var extension = Path.GetExtension(full);
            if (extension.Equals(".zip", StringComparison.OrdinalIgnoreCase) || extension.Equals(".backup", StringComparison.OrdinalIgnoreCase) || extension.Equals(".json", StringComparison.OrdinalIgnoreCase)) return true;
            if (Path.GetFileName(full).StartsWith(".", StringComparison.Ordinal)) return true;
        }
        return Path.GetFileName(full).Contains(".ybackup-", StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> Ancestors(string relativePath)
    {
        var index = relativePath.LastIndexOf('/');
        while (index > 0)
        {
            yield return relativePath[..index];
            index = relativePath[..index].LastIndexOf('/');
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> StateGuards = new(StringComparer.OrdinalIgnoreCase);
}
