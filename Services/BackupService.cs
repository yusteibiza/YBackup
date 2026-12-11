using System.IO.Compression;
using System.Text;
using ICSharpCode.SharpZipLib.Zip;

namespace YBackup.Services;

public static class BackupService
{
    public static async Task<OperationResult> CreateAsync(BackupRequest request, Action<string>? progress = null, CancellationToken cancellationToken = default)
    {
        if (request.Sources.Count == 0 && request.DatabaseEngine == DatabaseEngine.None && string.IsNullOrWhiteSpace(request.SourceLocation)) return new(false, "Selecciona al menos un archivo o carpeta.");
        if (request.Sources.Any(IsWindowsDevicePath) || IsWindowsDevicePath(request.SourceLocation))
            return new(false, "Uno de los orígenes apunta a un dispositivo reservado de Windows (por ejemplo, NUL). Quita ese origen y selecciona un archivo o carpeta normal.");
        if (request.Kind != BackupKind.Full)
            return await DifferentialBackupService.CreateAsync(request, progress, cancellationToken);
        if (request.DatabaseEngine != DatabaseEngine.None && request.DatabaseNames is { Count: > 0 })
            return await DatabaseBackupService.CreateManyAsync(request, progress, cancellationToken);
        if (request.DatabaseEngine != DatabaseEngine.None)
            return await DatabaseBackupService.CreateAsync(request, progress, cancellationToken);

        var destination = Path.GetFullPath(request.Destination);
        Directory.CreateDirectory(destination);
        if (request.Sources.Count == 0 && !string.IsNullOrWhiteSpace(request.SourceLocation)) request = request with { Sources = new[] { request.SourceLocation } };
        var extension = request.Compression == CompressionKind.Zip ? ".zip" : ".backup";
        var safeName = SafeName(request.Name);
        var instanceId = Guid.NewGuid().ToString("N")[..8];
        var output = Path.Combine(destination, $"{safeName}-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{instanceId}{(request.Password is not null && request.Compression == CompressionKind.Zip ? ".aes" : "")}{extension}");
        var issues = new List<BackupFileIssue>();
        var included = 0;
        try
        {
            progress?.Invoke("Preparando copia…");
            if (request.Compression == CompressionKind.Zip)
            {
                if (!string.IsNullOrEmpty(request.Password)) included = await CreateEncryptedZipAsync(request, output, issues, progress, cancellationToken);
                else included = await CreateZipAsync(request, output, issues, progress, cancellationToken);
            }
            else
            {
                included = await CreatePlainContainerAsync(request, output, issues, progress, cancellationToken);
            }
            if (included == 0 && issues.Count > 0)
            {
                TryDelete(output);
                return new(false, "No se pudo copiar ningún archivo." + BackupFileErrors.Describe(issues)) { FileIssues = issues };
            }
            var size = new FileInfo(output).Length;
            cancellationToken.ThrowIfCancellationRequested();
            ActivityLog.Add($"Copia «{request.Name}» completada ({FormatSize(size)})." +
                (issues.Count > 0 ? $" Se omitieron {issues.Count} archivos o carpetas; consulta los errores del registro." : ""),
                issues.Count > 0 ? "Error" : "Información", "Copia", output);
            if (issues.Count == 0) ApplyRetention(request.Destination, SafeName(request.Name), request.RetentionCount);
            return new(true, $"La copia se ha guardado en:\n{output}\n\nTamaño: {FormatSize(size)}. Archivos incluidos: {included}." +
                (issues.Count > 0 ? " La retención se ha pospuesto para conservar copias anteriores completas." : "") +
                BackupFileErrors.Describe(issues), output, included) { FileIssues = issues };
        }
        catch (OperationCanceledException)
        {
            TryDelete(output);
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            ActivityLog.Add($"Error al crear «{request.Name}»: {ex.Message}", "Error", "Copia", output);
            TryDelete(output);
            return new(false, $"No se pudo completar la copia.\n{ex.Message}");
        }
    }

    public static void ApplyRetention(string destination, string name, int keep)
    {
        if (keep < 1) return;
        if (!Directory.Exists(destination)) return;
        foreach (var stale in Directory.EnumerateFiles(destination, $".{name}.ybackup-state.json", SearchOption.TopDirectoryOnly))
        {
            var stateId = DifferentialBackupService.GetStateBackupId(stale);
            if (stateId is null || !Directory.EnumerateFiles(destination, "*.zip", SearchOption.TopDirectoryOnly).Any(file => DifferentialBackupService.GetBackupId(file) == stateId)) TryDelete(stale);
        }
        var files = Directory.EnumerateFiles(destination, $"{name}-*", SearchOption.TopDirectoryOnly)
            .Where(file => file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".backup", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(File.GetLastWriteTimeUtc).ToList();
        var retained = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var standalone = files.Where(file => !DifferentialBackupService.IsManagedArchive(file)).Take(keep).ToArray();
        foreach (var file in standalone) retained.Add(file);
        var differential = files.Where(file => DifferentialBackupService.IsManagedArchive(file))
            .OrderByDescending(file => File.GetLastWriteTimeUtc(file)).ToArray();
        var remaining = Math.Max(0, keep - standalone.Length);
        foreach (var file in differential.Take(remaining)) retained.Add(file);
        foreach (var archive in files.Where(DifferentialBackupService.IsManagedArchive).Where(retained.Contains).ToArray())
        {
            try
            {
                foreach (var dependency in DifferentialBackupService.FindRestoreChain(archive)) retained.Add(dependency);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
        }
        foreach (var old in files.Where(file => !retained.Contains(file))) TryDelete(old);
    }

    private static async Task<int> CreateZipAsync(BackupRequest request, string output, List<BackupFileIssue> issues, Action<string>? progress, CancellationToken ct)
    {
        using var file = new FileStream(output, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 131072, useAsync: true);
        using var archive = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: false, Encoding.UTF8);
        var compression = request.Level == CompressionLevel.Store ? System.IO.Compression.CompressionLevel.NoCompression : request.Level == CompressionLevel.Fast ? System.IO.Compression.CompressionLevel.Fastest : System.IO.Compression.CompressionLevel.Optimal;
        var included = 0;
        for (var sourceIndex = 0; sourceIndex < request.Sources.Count; sourceIndex++)
        {
            var source = request.Sources[sourceIndex];
            ct.ThrowIfCancellationRequested();
            if (File.Exists(source))
            {
                var name = ArchiveFileName(source);
                if (await AddFileAsync(archive, source, ArchiveEntryPath(request.Sources, sourceIndex, name, false), output, compression, issues, progress, ct)) included++;
            }
            else if (Directory.Exists(source))
            {
                var root = Path.GetFullPath(source).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                foreach (var filePath in EnumerateSourceFiles(source, request.Destination, IsRecursiveSource(request, source), (path, ex) => BackupFileErrors.Add(issues, path, ex)))
                {
                    ct.ThrowIfCancellationRequested();
                    if (await AddFileAsync(archive, filePath, ArchiveEntryPath(request.Sources, sourceIndex, Path.GetRelativePath(root, filePath), true, source), output, compression, issues, progress, ct)) included++;
                }
            }
            else BackupFileErrors.Add(issues, source, new FileNotFoundException("No se encontró el origen seleccionado.", source));
        }
        return included;
    }

    private static async Task<int> CreateEncryptedZipAsync(BackupRequest request, string output, List<BackupFileIssue> issues, Action<string>? progress, CancellationToken ct)
    {
        using var file = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, useAsync: false);
        using var archive = new ZipOutputStream(file) { IsStreamOwner = false, Password = request.Password };
        archive.SetLevel(request.Level switch { CompressionLevel.Store => 0, CompressionLevel.Fast => 1, CompressionLevel.Maximum => 9, _ => 5 });
        var included = 0;
        for (var sourceIndex = 0; sourceIndex < request.Sources.Count; sourceIndex++)
        {
            var source = request.Sources[sourceIndex];
            ct.ThrowIfCancellationRequested();
            if (File.Exists(source))
            {
                var name = ArchiveFileName(source);
                if (await AddEncryptedFileAsync(archive, source, ArchiveEntryPath(request.Sources, sourceIndex, name, false), output, issues, progress, ct)) included++;
            }
            else if (Directory.Exists(source))
            {
                var root = Path.GetFullPath(source).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                foreach (var filePath in EnumerateSourceFiles(source, request.Destination, IsRecursiveSource(request, source), (path, ex) => BackupFileErrors.Add(issues, path, ex)))
                {
                    ct.ThrowIfCancellationRequested();
                    if (await AddEncryptedFileAsync(archive, filePath, ArchiveEntryPath(request.Sources, sourceIndex, Path.GetRelativePath(root, filePath), true, source), output, issues, progress, ct)) included++;
                }
            }
            else BackupFileErrors.Add(issues, source, new FileNotFoundException("No se encontró el origen seleccionado.", source));
        }
        archive.Finish();
        await file.FlushAsync(ct);
        return included;
    }

    private static async Task<bool> AddEncryptedFileAsync(ZipOutputStream archive, string source, string entryName, string output, List<BackupFileIssue> issues, Action<string>? progress, CancellationToken ct)
    {
        progress?.Invoke($"Comprimiendo {Path.GetFileName(source)}…");
        var staged = await BackupFileErrors.StageAsync(source, Path.GetDirectoryName(output)!, issues, ct);
        if (staged is null) return false;
        try
        {
            var entry = new ZipEntry(entryName.Replace('\\', '/')) { DateTime = File.GetLastWriteTime(source), AESKeySize = 256 };
            archive.PutNextEntry(entry);
            await using var input = new FileStream(staged, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, useAsync: true);
            await input.CopyToAsync(archive, 131072, ct);
            archive.CloseEntry();
            return true;
        }
        finally { BackupFileErrors.TryDelete(staged); }
    }

    private static async Task<bool> AddFileAsync(ZipArchive archive, string source, string entryName, string output, System.IO.Compression.CompressionLevel compression, List<BackupFileIssue> issues, Action<string>? progress, CancellationToken ct)
    {
        progress?.Invoke($"Añadiendo {Path.GetFileName(source)}…");
        var staged = await BackupFileErrors.StageAsync(source, Path.GetDirectoryName(output)!, issues, ct);
        if (staged is null) return false;
        try
        {
            var entry = archive.CreateEntry(entryName.Replace('\\', '/'), compression);
            entry.LastWriteTime = new DateTimeOffset(File.GetLastWriteTime(source));
            await using var input = new FileStream(staged, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, useAsync: true);
            await using var entryOutput = entry.Open();
            await input.CopyToAsync(entryOutput, 131072, ct);
            return true;
        }
        finally { BackupFileErrors.TryDelete(staged); }
    }

    private static async Task<int> CreatePlainContainerAsync(BackupRequest request, string output, List<BackupFileIssue> issues, Action<string>? progress, CancellationToken ct)
    {
        await using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, useAsync: true);
        await stream.WriteAsync(Encoding.UTF8.GetBytes("YBACKUP/1\n"), ct);
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        var included = 0;
        for (var sourceIndex = 0; sourceIndex < request.Sources.Count; sourceIndex++)
        {
            var source = request.Sources[sourceIndex];
            var paths = File.Exists(source) ? [source] : Directory.Exists(source)
                ? EnumerateSourceFiles(source, request.Destination, IsRecursiveSource(request, source), (path, ex) => BackupFileErrors.Add(issues, path, ex)).ToArray()
                : Array.Empty<string>();
            if (paths.Length == 0 && !Directory.Exists(source) && !File.Exists(source))
                BackupFileErrors.Add(issues, source, new FileNotFoundException("No se encontró el origen seleccionado.", source));
            var basePath = Directory.Exists(source) ? Path.GetFullPath(source).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar : Path.GetDirectoryName(Path.GetFullPath(source))! + Path.DirectorySeparatorChar;
            foreach (var path in paths)
            {
                ct.ThrowIfCancellationRequested();
                var staged = await BackupFileErrors.StageAsync(path, Path.GetDirectoryName(output)!, issues, ct);
                if (staged is null) continue;
                try
                {
                var relative = ArchiveEntryPath(request.Sources, sourceIndex, Path.GetRelativePath(basePath, path).Replace('\\', '/'), Directory.Exists(source), source);
                var name = Encoding.UTF8.GetBytes(relative);
                var length = new FileInfo(staged).Length;
                progress?.Invoke($"Copiando {Path.GetFileName(path)}…");
                writer.Write(name.Length);
                writer.Write(name);
                writer.Write(length);
                writer.Flush();
                await using var input = new FileStream(staged, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, useAsync: true);
                await input.CopyToAsync(stream, 131072, ct);
                included++;
                }
                finally { BackupFileErrors.TryDelete(staged); }
            }
        }
        return included;
    }

    internal static string ArchiveEntryPath(IReadOnlyList<string> sources, int sourceIndex, string relativePath, bool directorySource, string? sourcePath = null)
    {
        if (sources.Count <= 1) return relativePath.Replace('\\', '/');
        var source = sourcePath ?? sources[sourceIndex];
        var rootName = GetArchiveSourceName(source);
        var duplicateIndex = 1;
        for (var i = 0; i < sourceIndex; i++)
        {
            if (string.Equals(GetArchiveSourceName(sources[i]), rootName, StringComparison.OrdinalIgnoreCase)) duplicateIndex++;
        }
        var uniqueName = duplicateIndex == 1 ? rootName : AddNumericSuffix(rootName, duplicateIndex);
        if (!directorySource) return uniqueName;
        return $"{uniqueName}/{relativePath.Replace('\\', '/') }";
    }

    private static string ArchiveFileName(string source) =>
        source.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && Path.GetFileName(source).StartsWith("YBackup-", StringComparison.OrdinalIgnoreCase)
            ? "YBackup.database.json"
            : Path.GetFileName(source);

    private static string GetArchiveSourceName(string source)
    {
        if (Directory.Exists(source))
        {
            var folderName = Path.GetFileName(Path.GetFullPath(source).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            return string.IsNullOrWhiteSpace(folderName) ? "Raiz" : folderName;
        }
        return ArchiveFileName(source);
    }

    private static string AddNumericSuffix(string name, int number)
    {
        var extension = Path.GetExtension(name);
        return $"{name[..^extension.Length]} ({number}){extension}";
    }

    public static async Task<OperationResult> RestoreAsync(string archivePath, string destination, string? password = null, IReadOnlySet<string>? selectedFiles = null, CancellationToken ct = default)
    {
        string? staging = null;
        try
        {
            if (!File.Exists(archivePath)) return new(false, "No se encuentra el archivo de copia seleccionado.");
            var finalDestination = Path.GetFullPath(destination);
            Directory.CreateDirectory(finalDestination);
            staging = Path.Combine(finalDestination, $".ybackup-restore-{Guid.NewGuid():N}");
            Directory.CreateDirectory(staging);
            if (Path.GetExtension(archivePath).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                if (DifferentialBackupService.IsDifferentialArchive(archivePath))
                {
                    var differential = await DifferentialBackupService.RestoreAsync(archivePath, staging, selectedFiles, ct);
                    if (!differential.Success) return differential;
                }
                if (archivePath.EndsWith(".aes.zip", StringComparison.OrdinalIgnoreCase))
                    await ExtractEncryptedZipAsync(archivePath, staging, password ?? string.Empty, selectedFiles, ct);
                else if (!DifferentialBackupService.IsDifferentialArchive(archivePath)) await ExtractZipAsync(archivePath, staging, selectedFiles, ct);
            }
            else if (await HasPlainHeaderAsync(archivePath)) await ExtractPlainContainerAsync(archivePath, staging, selectedFiles, ct);
            else return new(false, "Formato de copia no reconocido. Selecciona un ZIP o un contenedor .backup de YBackup.");
            await CommitRestoreStageAsync(staging, finalDestination, ct);
            ActivityLog.Add($"Restauración completada desde «{Path.GetFileName(archivePath)}».", "Información", "Restauración", finalDestination);
            return new(true, $"La copia se ha restaurado en:\n{finalDestination}");
        }
        catch (RestoreRollbackException ex)
        {
            ActivityLog.Add($"La restauración falló y la reversión quedó incompleta. Los originales recuperables se conservaron en «{ex.RecoveryFolder}». Detalle: {ex.Message}", "Error", "Restauración", archivePath);
            return new(false, $"No se pudo completar la restauración y no fue posible revertir todos los cambios. Los archivos de recuperación se conservaron en:\n{ex.RecoveryFolder}\n{ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ICSharpCode.SharpZipLib.SharpZipBaseException or ArgumentException or NotSupportedException or InvalidOperationException)
        {
            ActivityLog.Add($"Error en restauración: {ex.Message}", "Error", "Restauración", archivePath);
            return new(false, $"No se pudo restaurar la copia.\n{ex.Message}");
        }
        finally
        {
            if (staging is not null) try { Directory.Delete(staging, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static async Task CommitRestoreStageAsync(string staging, string destination, CancellationToken ct)
    {
        var rollback = Path.Combine(destination, $".ybackup-restore-rollback-{Guid.NewGuid():N}");
        var journal = Path.Combine(rollback, "changes.jsonl");
        var createdDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Directory.CreateDirectory(rollback);
        await using var journalStream = new FileStream(journal, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536, useAsync: true);
        await using var writer = new StreamWriter(journalStream);
        try
        {
            foreach (var file in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                var relative = Path.GetRelativePath(staging, file);
                var target = SafeDestinationPath(destination, relative);
                var parent = Path.GetDirectoryName(target)!;
                EnsureRestoreDirectory(parent, destination, createdDirectories);
                if (Directory.Exists(target)) throw new IOException($"El destino de restauración ya es una carpeta: {target}");

                var existed = File.Exists(target);
                if (existed)
                {
                    var backup = SafeDestinationPath(Path.Combine(rollback, "originals"), relative);
                    EnsureRestoreDirectory(Path.GetDirectoryName(backup)!, rollback, createdDirectories: null);
                    await CopyRestoreFileAsync(target, backup, overwrite: false, ct);
                }

                // Journal before writing the target so any copy error can be rolled back.
                var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(relative));
                await writer.WriteLineAsync($"{encoded}|{(existed ? '1' : '0')}");
                ct.ThrowIfCancellationRequested();
                await CopyRestoreFileAsync(file, target, overwrite: existed, ct);
            }
            ct.ThrowIfCancellationRequested();
        }
        catch (Exception commitError)
        {
            try { await writer.FlushAsync(CancellationToken.None); } catch (IOException) { }
            try
            {
                await writer.DisposeAsync();
                await RollbackRestoreAsync(journal, rollback, destination, createdDirectories);
                Directory.Delete(rollback, recursive: true);
            }
            catch (Exception rollbackError)
            {
                throw new RestoreRollbackException(rollback, $"Commit error: {commitError.Message} Revert error: {rollbackError.Message}");
            }
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(commitError).Throw();
            throw;
        }
        await writer.DisposeAsync();
        Directory.Delete(rollback, recursive: true);
    }

    private static void EnsureRestoreDirectory(string path, string boundary, HashSet<string>? createdDirectories)
    {
        var missing = new Stack<string>();
        var current = path;
        while (!Directory.Exists(current))
        {
            if (!IsWithinDirectory(boundary, current)) throw new InvalidDataException("La ruta de restauración sale de la carpeta de destino.");
            missing.Push(current);
            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
                throw new IOException($"No se pudo crear la carpeta de destino: {path}");
            current = parent;
        }
        while (missing.Count > 0)
        {
            var directory = missing.Pop();
            Directory.CreateDirectory(directory);
            createdDirectories?.Add(directory);
        }
    }

    private static bool IsWithinDirectory(string root, string path)
    {
        var prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    private static async Task RollbackRestoreAsync(string journal, string rollback, string destination, HashSet<string> createdDirectories)
    {
        var failures = new List<string>();
        if (File.Exists(journal))
        {
            foreach (var line in File.ReadLines(journal))
            {
                var separator = line.LastIndexOf('|');
                if (separator <= 0) { failures.Add("El diario de reversión contiene una entrada inválida."); continue; }
                try
                {
                    var relative = Encoding.UTF8.GetString(Convert.FromBase64String(line[..separator]));
                    var target = SafeDestinationPath(destination, relative);
                    if (File.Exists(target)) File.Delete(target);
                    if (line[(separator + 1)..] == "1")
                    {
                        var backup = SafeDestinationPath(Path.Combine(rollback, "originals"), relative);
                        if (!File.Exists(backup)) throw new FileNotFoundException("Falta la copia temporal del archivo original.", backup);
                        EnsureRestoreDirectory(Path.GetDirectoryName(target)!, destination, createdDirectories);
                        await CopyRestoreFileAsync(backup, target, overwrite: true, CancellationToken.None);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
                {
                    failures.Add(ex.Message);
                }
            }
        }
        foreach (var directory in createdDirectories.OrderByDescending(path => path.Length))
        {
            try { if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failures.Add(ex.Message); }
        }
        if (failures.Count > 0) throw new IOException(string.Join(Environment.NewLine, failures.Take(10)));
    }

    private static async Task CopyRestoreFileAsync(string source, string destination, bool overwrite, CancellationToken ct)
    {
        var mode = overwrite ? FileMode.Create : FileMode.CreateNew;
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, useAsync: true);
        await using var output = new FileStream(destination, mode, FileAccess.Write, FileShare.None, 131072, useAsync: true);
        await input.CopyToAsync(output, 131072, ct);
        await output.FlushAsync(ct);
    }

    private sealed class RestoreRollbackException(string recoveryFolder, string message) : IOException(message)
    {
        public string RecoveryFolder { get; } = recoveryFolder;
    }

    public static async Task<DatabaseArchiveMetadata?> ReadDatabaseMetadataAsync(string archivePath, string? password = null, CancellationToken ct = default)
    {
        const string metadataEntry = "YBackup.database.json";
        if (Path.GetExtension(archivePath).Equals(".backup", StringComparison.OrdinalIgnoreCase))
        {
            var plain = await ReadPlainContainerIndexAsync(archivePath, ct);
            return plain.Metadata is null ? null : System.Text.Json.JsonSerializer.Deserialize<DatabaseArchiveMetadata>(plain.Metadata);
        }
        if (!Path.GetExtension(archivePath).Equals(".zip", StringComparison.OrdinalIgnoreCase)) return null;
        if (archivePath.EndsWith(".aes.zip", StringComparison.OrdinalIgnoreCase))
        {
            using var input = File.OpenRead(archivePath);
            using var zip = new ICSharpCode.SharpZipLib.Zip.ZipFile(input) { Password = password ?? throw new InvalidOperationException("Esta copia necesita contraseña.") };
            var entry = zip.GetEntry(metadataEntry);
            if (entry is null) return null;
            await using var stream = zip.GetInputStream(entry);
            return await System.Text.Json.JsonSerializer.DeserializeAsync<DatabaseArchiveMetadata>(stream, cancellationToken: ct);
        }
        using var archive = System.IO.Compression.ZipFile.OpenRead(archivePath);
        var plainEntry = archive.GetEntry(metadataEntry);
        if (plainEntry is null) return null;
        await using var plainStream = plainEntry.Open();
        return await System.Text.Json.JsonSerializer.DeserializeAsync<DatabaseArchiveMetadata>(plainStream, cancellationToken: ct);
    }

    public static async Task<OperationResult> RestoreDatabaseAsync(string archivePath, string? password, DatabaseEngine engine, string connectionString, string databaseName, CancellationToken ct = default)
    {
        var metadata = await ReadDatabaseMetadataAsync(archivePath, password, ct);
        if (metadata is null) return new(false, "El archivo seleccionado no contiene una copia de base de datos de YBackup.");
        if (metadata.Engine != engine) return new(false, $"Esta copia es de {metadata.Engine}. Selecciona ese motor para restaurarla.");
        var stagingRoot = engine == DatabaseEngine.SqlServer
            ? Path.GetDirectoryName(Path.GetFullPath(archivePath))!
            : Path.GetTempPath();
        var staging = Path.Combine(stagingRoot, $".ybackup-restore-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            var extracted = await RestoreAsync(archivePath, staging, password, null, ct);
            if (!extracted.Success) return extracted;
            var dump = Directory.EnumerateFiles(staging, "*" + metadata.Extension, SearchOption.TopDirectoryOnly).FirstOrDefault();
            if (dump is null) return new(false, "El respaldo de base de datos no se encontró dentro del ZIP.");
            return engine == DatabaseEngine.SqlServer
                ? await DatabaseBackupService.RestoreAsync(engine, connectionString, databaseName, dump, staging, ct)
                : await DatabaseBackupService.RestoreAsync(engine, connectionString, databaseName, dump, ct);
        }
        finally { try { Directory.Delete(staging, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    public static async Task<IReadOnlyList<string>> ListFilesAsync(string archivePath, string? password = null, CancellationToken ct = default)
    {
        if (DifferentialBackupService.IsManagedArchive(archivePath))
            return DifferentialBackupService.GetFiles(archivePath);
        if (archivePath.EndsWith(".aes.zip", StringComparison.OrdinalIgnoreCase))
        {
            using var input = File.OpenRead(archivePath);
            using var zip = new ICSharpCode.SharpZipLib.Zip.ZipFile(input) { Password = password ?? throw new InvalidOperationException("Esta copia necesita contraseña.") };
            var entries = new List<string>();
            foreach (ZipEntry? entry in zip) { ct.ThrowIfCancellationRequested(); if (entry is { IsFile: true }) entries.Add(entry.Name); }
            return entries;
        }
        if (Path.GetExtension(archivePath).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var archive = System.IO.Compression.ZipFile.OpenRead(archivePath);
            return archive.Entries.Where(entry => !entry.FullName.EndsWith('/')).Select(entry => entry.FullName).ToArray();
        }
        if (Path.GetExtension(archivePath).Equals(".backup", StringComparison.OrdinalIgnoreCase))
        {
            var plain = await ReadPlainContainerIndexAsync(archivePath, ct);
            return plain.Files.Where(name => !name.Equals("YBackup.database.json", StringComparison.OrdinalIgnoreCase)).ToArray();
        }
        return [];
    }

    private static async Task<(IReadOnlyList<string> Files, byte[]? Metadata)> ReadPlainContainerIndexAsync(string path, CancellationToken ct)
    {
        if (!await HasPlainHeaderAsync(path)) throw new InvalidDataException("El contenedor .backup no tiene una cabecera válida de YBackup.");
        var files = new List<string>();
        byte[]? metadata = null;
        await using var stream = File.OpenRead(path);
        stream.Position = 10;
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        while (stream.Position < stream.Length)
        {
            ct.ThrowIfCancellationRequested();
            if (stream.Length - stream.Position < sizeof(int)) throw new InvalidDataException("Índice de archivo incompleto.");
            var nameLength = reader.ReadInt32();
            if (nameLength is < 1 or > 32768 || nameLength > stream.Length - stream.Position) throw new InvalidDataException("Nombre de fichero no válido en el contenedor.");
            var nameBytes = reader.ReadBytes(nameLength);
            if (nameBytes.Length != nameLength || stream.Length - stream.Position < sizeof(long)) throw new InvalidDataException("Entrada incompleta en el contenedor.");
            var name = Encoding.UTF8.GetString(nameBytes);
            var length = reader.ReadInt64();
            if (length < 0 || length > stream.Length - stream.Position) throw new InvalidDataException("Tamaño de fichero no válido en el contenedor.");
            files.Add(name);
            if (name.Equals("YBackup.database.json", StringComparison.OrdinalIgnoreCase))
            {
                if (length > 1024 * 1024) throw new InvalidDataException("Los metadatos de base de datos exceden el tamaño permitido.");
                metadata = reader.ReadBytes((int)length);
                if (metadata.Length != length) throw new EndOfStreamException("Metadatos incompletos.");
            }
            else stream.Seek(length, SeekOrigin.Current);
        }
        return (files, metadata);
    }

    private static async Task ExtractZipAsync(string source, string destination, IReadOnlySet<string>? selected, CancellationToken ct)
    {
        using var archive = System.IO.Compression.ZipFile.OpenRead(source);
        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (selected is not null && !selected.Contains(entry.FullName)) continue;
            var path = SafeExtractPath(destination, entry.FullName);
            if (entry.FullName.EndsWith('/')) { Directory.CreateDirectory(path); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tempPath = path + ".ybackup-tmp";
            try
            {
                await using (var input = entry.Open())
                await using (var output = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 131072, useAsync: true))
                    await input.CopyToAsync(output, 131072, ct);
                File.Move(tempPath, path, overwrite: true);
            }
            finally { TryDelete(tempPath); }
        }
    }

    private static async Task ExtractEncryptedZipAsync(string source, string destination, string password, IReadOnlySet<string>? selected, CancellationToken ct)
    {
        using var input = File.OpenRead(source);
        using var file = new ICSharpCode.SharpZipLib.Zip.ZipFile(input) { Password = password };
        foreach (ZipEntry? entry in file)
        {
            if (entry is null || !entry.IsFile) continue;
            ct.ThrowIfCancellationRequested();
            if (selected is not null && !selected.Contains(entry.Name)) continue;
            var outputPath = SafeExtractPath(destination, entry.Name);
            if (entry.IsDirectory) { Directory.CreateDirectory(outputPath); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
            var tempPath = outputPath + ".ybackup-tmp";
            try
            {
                using var encryptedInput = file.GetInputStream(entry);
                await using (var output = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 131072, useAsync: true))
                    await encryptedInput.CopyToAsync(output, 131072, ct);
                File.Move(tempPath, outputPath, overwrite: true);
            }
            finally { TryDelete(tempPath); }
        }
    }

    private static async Task<bool> HasPlainHeaderAsync(string path)
    {
        var bytes = new byte[10];
        await using var file = File.OpenRead(path);
        return await file.ReadAsync(bytes) == bytes.Length && Encoding.UTF8.GetString(bytes) == "YBACKUP/1\n";
    }

    private static async Task ExtractPlainContainerAsync(string source, string destination, IReadOnlySet<string>? selected, CancellationToken ct)
    {
        await using var stream = File.OpenRead(source);
        stream.Position = 10;
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        while (stream.Position < stream.Length)
        {
            ct.ThrowIfCancellationRequested();
            if (stream.Length - stream.Position < sizeof(int)) throw new InvalidDataException("Índice de archivo incompleto.");
            var nameLength = reader.ReadInt32();
            if (nameLength is < 1 or > 32768 || nameLength > stream.Length - stream.Position) throw new InvalidDataException("Nombre de fichero no válido.");
            var nameBytes = reader.ReadBytes(nameLength);
            if (nameBytes.Length != nameLength || stream.Length - stream.Position < sizeof(long)) throw new InvalidDataException("Entrada incompleta en la copia.");
            var name = Encoding.UTF8.GetString(nameBytes);
            var remaining = reader.ReadInt64();
            if (remaining < 0 || remaining > stream.Length - stream.Position) throw new InvalidDataException("Tamaño de fichero no válido en la copia.");
            if (selected is not null && !selected.Contains(name)) { stream.Seek(remaining, SeekOrigin.Current); continue; }
            var path = SafeExtractPath(destination, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tempPath = path + ".ybackup-tmp";
            try
            {
                await using (var output = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 131072, useAsync: true))
                {
                    var buffer = new byte[131072];
                    while (remaining > 0)
                    {
                        var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), ct);
                        if (read == 0) throw new EndOfStreamException("La copia está incompleta.");
                        await output.WriteAsync(buffer.AsMemory(0, read), ct);
                        remaining -= read;
                    }
                }
                File.Move(tempPath, path, overwrite: true);
            }
            finally { TryDelete(tempPath); }
        }
    }

    internal static string SafeDestinationPath(string destination, string relative)
    {
        var root = Path.GetFullPath(destination).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("La copia contiene una ruta no segura.");
        return full;
    }

    private static string SafeExtractPath(string destination, string relative)
    {
        return SafeDestinationPath(destination, relative);
    }

    internal static string SafeName(string name) => string.Concat(name.Split(Path.GetInvalidFileNameChars())).Trim() is { Length: > 0 } safe ? safe : "Copia";
    internal static string SafeTaskFolderName(string name)
    {
        var safe = SafeName(name).TrimEnd('.', ' ');
        if (safe.Length == 0 || safe is "." or "..") safe = "Tarea";
        var deviceName = safe.Split('.')[0];
        if (deviceName.Equals("CON", StringComparison.OrdinalIgnoreCase) || deviceName.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
            deviceName.Equals("AUX", StringComparison.OrdinalIgnoreCase) || deviceName.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
            System.Text.RegularExpressions.Regex.IsMatch(deviceName, @"^(COM|LPT)[1-9]$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            safe = $"_{safe}";
        return safe;
    }
    internal static bool IsRecursiveSource(BackupRequest request, string source) =>
        request.NonRecursiveSources?.Contains(source, StringComparer.OrdinalIgnoreCase) != true;

    internal static IEnumerable<string> EnumerateSourceFiles(string source, string destination, bool recursive = true, Action<string, Exception>? onError = null)
    {
        var sourceRoot = Path.GetFullPath(source);
        var destinationPath = Path.GetFullPath(destination);
        var relativeDestination = Path.GetRelativePath(sourceRoot, destinationPath);
        if (relativeDestination == ".") throw new InvalidOperationException("El destino de la copia no puede ser la misma carpeta que el origen.");
        var destinationInsideSource = !Path.IsPathRooted(relativeDestination) && relativeDestination != ".." && !relativeDestination.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        var destinationPrefix = Path.EndsInDirectorySeparator(destinationPath) ? destinationPath : destinationPath + Path.DirectorySeparatorChar;
        var pending = new Stack<string>();
        pending.Push(source);
        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            string[] files;
            try { files = Directory.GetFiles(directory); }
            catch (Exception ex) when (BackupFileErrors.IsFileError(ex))
            {
                if (onError is null) throw;
                onError(directory, ex);
                continue;
            }
            foreach (var path in files)
            {
                if (Path.GetFileName(path).Equals(LocalDestinationBinding.MarkerFileName, StringComparison.OrdinalIgnoreCase)) continue;
                if (IsWindowsDevicePath(path) || IsReservedDeviceName(Path.GetFileName(path))) continue;
                var fullPath = Path.GetFullPath(path);
                try { if ((File.GetAttributes(fullPath) & FileAttributes.Device) != 0) continue; }
                catch (Exception ex) when (BackupFileErrors.IsFileError(ex))
                {
                    if (onError is null) throw;
                    onError(path, ex);
                    continue;
                }
                if (destinationInsideSource && (fullPath.Equals(destinationPath, StringComparison.OrdinalIgnoreCase) || fullPath.StartsWith(destinationPrefix, StringComparison.OrdinalIgnoreCase))) continue;
                yield return path;
            }
            if (!recursive) continue;
            string[] directories;
            try { directories = Directory.GetDirectories(directory); }
            catch (Exception ex) when (BackupFileErrors.IsFileError(ex))
            {
                if (onError is null) throw;
                onError(directory, ex);
                continue;
            }
            foreach (var child in directories)
            {
                if (destinationInsideSource && (child.Equals(destinationPath, StringComparison.OrdinalIgnoreCase) || child.StartsWith(destinationPrefix, StringComparison.OrdinalIgnoreCase))) continue;
                try { if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0) continue; }
                catch (Exception ex) when (BackupFileErrors.IsFileError(ex))
                {
                    if (onError is null) throw;
                    onError(child, ex);
                    continue;
                }
                pending.Push(child);
            }
        }
    }
    private static bool IsWindowsDevicePath(string? path) =>
        !string.IsNullOrWhiteSpace(path) && (path.StartsWith("\\\\.\\", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("\\\\?\\GLOBALROOT\\", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("\\Device\\", StringComparison.OrdinalIgnoreCase));

    private static bool IsReservedDeviceName(string name)
    {
        var baseName = Path.GetFileNameWithoutExtension(name).TrimEnd(' ', '.');
        return baseName.Equals("CON", StringComparison.OrdinalIgnoreCase)
            || baseName.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || baseName.Equals("AUX", StringComparison.OrdinalIgnoreCase)
            || baseName.Equals("NUL", StringComparison.OrdinalIgnoreCase)
            || System.Text.RegularExpressions.Regex.IsMatch(baseName, @"^(COM|LPT)[1-9¹²³]$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }
    private static string FormatSize(long size) => size switch
    {
        >= 1_073_741_824 => $"{size / 1_073_741_824d:0.00} GB",
        >= 1_048_576 => $"{size / 1_048_576d:0.0} MB",
        >= 1024 => $"{size / 1024d:0.0} KB",
        _ => $"{size:N0} bytes"
    };
    private static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } }
}
