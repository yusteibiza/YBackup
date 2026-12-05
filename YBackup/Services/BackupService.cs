using System.IO.Compression;
using System.Text;
using ICSharpCode.SharpZipLib.Zip;

namespace YBackup.Services;

public static class BackupService
{
    public static async Task<OperationResult> CreateAsync(BackupRequest request, Action<string>? progress = null, CancellationToken cancellationToken = default)
    {
        if (request.Sources.Count == 0 && request.DatabaseEngine == DatabaseEngine.None && string.IsNullOrWhiteSpace(request.SourceLocation)) return new(false, "Selecciona al menos un archivo o carpeta.");
        if (request.Kind == BackupKind.Differential)
            return await DifferentialBackupService.CreateAsync(request, progress, cancellationToken);
        if (request.DatabaseEngine != DatabaseEngine.None)
            return await DatabaseBackupService.CreateAsync(request, progress, cancellationToken);

        var destination = Path.GetFullPath(request.Destination);
        Directory.CreateDirectory(destination);
        if (request.Sources.Count == 0 && !string.IsNullOrWhiteSpace(request.SourceLocation)) request = request with { Sources = new[] { request.SourceLocation } };
        var extension = request.Compression == CompressionKind.Zip ? ".zip" : ".backup";
        var output = Path.Combine(destination, $"{SafeName(request.Name)}-{DateTime.Now:yyyyMMdd-HHmmss}{(request.Password is not null && request.Compression == CompressionKind.Zip ? ".aes" : "")}{extension}");
        try
        {
            progress?.Invoke("Preparando copia…");
            if (request.Compression == CompressionKind.Zip)
            {
                if (!string.IsNullOrEmpty(request.Password)) await CreateEncryptedZipAsync(request, output, progress, cancellationToken);
                else await CreateZipAsync(request, output, progress, cancellationToken);
            }
            else
            {
                await CreatePlainContainerAsync(request, output, progress, cancellationToken);
            }
            var size = new FileInfo(output).Length;
            ActivityLog.Add($"Copia «{request.Name}» completada ({FormatSize(size)}).", path: output);
            ApplyRetention(request.Destination, SafeName(request.Name), request.RetentionCount);
            return new(true, $"La copia se ha guardado correctamente en:\n{output}\n\nTamaño: {FormatSize(size)}", output);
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
        foreach (var archive in files.Where(DifferentialBackupService.IsManagedArchive))
        {
            if (!retained.Contains(archive) || DifferentialBackupService.IsFullArchive(archive)) continue;
            var parentId = DifferentialBackupService.GetParentId(archive);
            if (parentId is null) continue;
            var parent = files.FirstOrDefault(file => DifferentialBackupService.IsFullArchive(file) && DifferentialBackupService.GetBackupId(file) == parentId);
            if (parent is not null) retained.Add(parent);
        }
        foreach (var old in files.Where(file => !retained.Contains(file))) TryDelete(old);
    }

    private static async Task CreateZipAsync(BackupRequest request, string output, Action<string>? progress, CancellationToken ct)
    {
        using var file = new FileStream(output, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 131072, useAsync: true);
        using var archive = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: false, Encoding.UTF8);
        var compression = request.Level == CompressionLevel.Store ? System.IO.Compression.CompressionLevel.NoCompression : request.Level == CompressionLevel.Fast ? System.IO.Compression.CompressionLevel.Fastest : System.IO.Compression.CompressionLevel.Optimal;
        foreach (var source in request.Sources)
        {
            ct.ThrowIfCancellationRequested();
            if (File.Exists(source)) await AddFileAsync(archive, source, Path.GetFileName(source), compression, progress, ct);
            else if (Directory.Exists(source))
            {
                var root = Path.GetFullPath(source).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                foreach (var filePath in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                {
                    ct.ThrowIfCancellationRequested();
                    await AddFileAsync(archive, filePath, Path.GetRelativePath(root, filePath), compression, progress, ct);
                }
            }
            else throw new FileNotFoundException("No se encontró el origen seleccionado.", source);
        }
    }

    private static async Task CreateEncryptedZipAsync(BackupRequest request, string output, Action<string>? progress, CancellationToken ct)
    {
        using var file = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, useAsync: false);
        using var archive = new ZipOutputStream(file) { IsStreamOwner = false, Password = request.Password };
        archive.SetLevel(request.Level switch { CompressionLevel.Store => 0, CompressionLevel.Fast => 1, CompressionLevel.Maximum => 9, _ => 5 });
        foreach (var source in request.Sources)
        {
            ct.ThrowIfCancellationRequested();
            if (File.Exists(source)) await AddEncryptedFileAsync(archive, source, Path.GetFileName(source), progress, ct);
            else if (Directory.Exists(source))
            {
                var root = Path.GetFullPath(source).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                foreach (var filePath in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                    await AddEncryptedFileAsync(archive, filePath, Path.GetRelativePath(root, filePath), progress, ct);
            }
            else throw new FileNotFoundException("No se encontró el origen seleccionado.", source);
        }
        archive.Finish();
        await file.FlushAsync(ct);
    }

    private static async Task AddEncryptedFileAsync(ZipOutputStream archive, string source, string entryName, Action<string>? progress, CancellationToken ct)
    {
        progress?.Invoke($"Comprimiendo {Path.GetFileName(source)}…");
        var entry = new ZipEntry(entryName.Replace('\\', '/')) { DateTime = File.GetLastWriteTime(source), AESKeySize = 256 };
        archive.PutNextEntry(entry);
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, useAsync: true);
        await input.CopyToAsync(archive, 131072, ct);
        archive.CloseEntry();
    }

    private static async Task AddFileAsync(ZipArchive archive, string source, string entryName, System.IO.Compression.CompressionLevel compression, Action<string>? progress, CancellationToken ct)
    {
        progress?.Invoke($"Añadiendo {Path.GetFileName(source)}…");
        var entry = archive.CreateEntry(entryName.Replace('\\', '/'), compression);
        entry.LastWriteTime = new DateTimeOffset(File.GetLastWriteTime(source));
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, useAsync: true);
        await using var output = entry.Open();
        await input.CopyToAsync(output, 131072, ct);
    }

    private static async Task CreatePlainContainerAsync(BackupRequest request, string output, Action<string>? progress, CancellationToken ct)
    {
        await using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, useAsync: true);
        await stream.WriteAsync(Encoding.UTF8.GetBytes("YBACKUP/1\n"), ct);
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        foreach (var source in request.Sources)
        {
            var paths = File.Exists(source) ? [source] : Directory.Exists(source) ? Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).ToArray() : throw new FileNotFoundException("No se encontró el origen seleccionado.", source);
            var basePath = Directory.Exists(source) ? Path.GetFullPath(source).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar : Path.GetDirectoryName(Path.GetFullPath(source))! + Path.DirectorySeparatorChar;
            foreach (var path in paths)
            {
                ct.ThrowIfCancellationRequested();
                var relative = Path.GetRelativePath(basePath, path).Replace('\\', '/');
                var name = Encoding.UTF8.GetBytes(relative);
                var length = new FileInfo(path).Length;
                progress?.Invoke($"Copiando {Path.GetFileName(path)}…");
                writer.Write(name.Length);
                writer.Write(name);
                writer.Write(length);
                writer.Flush();
                await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, useAsync: true);
                await input.CopyToAsync(stream, 131072, ct);
            }
        }
    }

    public static async Task<OperationResult> RestoreAsync(string archivePath, string destination, string? password = null, IReadOnlySet<string>? selectedFiles = null, CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(archivePath)) return new(false, "No se encuentra el archivo de copia seleccionado.");
            Directory.CreateDirectory(destination);
            if (Path.GetExtension(archivePath).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                if (DifferentialBackupService.IsDifferentialArchive(archivePath))
                    return await DifferentialBackupService.RestoreAsync(archivePath, destination, selectedFiles, ct);
                if (password is not null || archivePath.EndsWith(".aes.zip", StringComparison.OrdinalIgnoreCase))
                    await ExtractEncryptedZipAsync(archivePath, destination, password ?? string.Empty, selectedFiles, ct);
                else await ExtractZipAsync(archivePath, destination, selectedFiles, ct);
            }
            else if (await HasPlainHeaderAsync(archivePath)) await ExtractPlainContainerAsync(archivePath, destination, selectedFiles, ct);
            else return new(false, "Formato de copia no reconocido. Selecciona un ZIP o un contenedor .backup de YBackup.");
            ActivityLog.Add($"Restauración completada desde «{Path.GetFileName(archivePath)}».", "Información", "Restauración", destination);
            return new(true, $"La copia se ha restaurado en:\n{Path.GetFullPath(destination)}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ICSharpCode.SharpZipLib.SharpZipBaseException or ArgumentException or NotSupportedException or InvalidOperationException)
        {
            RemovePartialRestoreFiles(destination);
            ActivityLog.Add($"Error en restauración: {ex.Message}", "Error", "Restauración", archivePath);
            return new(false, $"No se pudo restaurar la copia.\n{ex.Message}");
        }
    }

    public static async Task<IReadOnlyList<string>> ListFilesAsync(string archivePath, string? password = null, CancellationToken ct = default)
    {
        if (DifferentialBackupService.IsManagedArchive(archivePath))
        {
            var chain = DifferentialBackupService.FindRestoreChain(archivePath);
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in chain)
            {
                using var archive = System.IO.Compression.ZipFile.OpenRead(item);
                foreach (var entry in archive.Entries.Where(entry => !entry.FullName.StartsWith(".ybackup/", StringComparison.Ordinal) && !entry.FullName.EndsWith('/'))) files.Add(entry.FullName);
            }
            return files.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToArray();
        }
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
        return [];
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
            await using var input = entry.Open();
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, useAsync: true);
            await input.CopyToAsync(output, 131072, ct);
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
            var nameLength = reader.ReadInt32();
            if (nameLength is < 1 or > 32768) throw new InvalidDataException("Nombre de fichero no válido.");
            var name = Encoding.UTF8.GetString(reader.ReadBytes(nameLength));
            var remaining = reader.ReadInt64();
            if (selected is not null && !selected.Contains(name)) { stream.Seek(remaining, SeekOrigin.Current); continue; }
            var path = SafeExtractPath(destination, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, useAsync: true);
            var buffer = new byte[131072];
            while (remaining > 0)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), ct);
                if (read == 0) throw new EndOfStreamException("La copia está incompleta.");
                await output.WriteAsync(buffer.AsMemory(0, read), ct);
                remaining -= read;
            }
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

    private static void RemovePartialRestoreFiles(string destination)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(destination, "*.ybackup-tmp", SearchOption.AllDirectories)) File.Delete(file);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string SafeName(string name) => string.Concat(name.Split(Path.GetInvalidFileNameChars())).Trim() is { Length: > 0 } safe ? safe : "Copia";
    private static string FormatSize(long size) => size switch { >= 1_073_741_824 => $"{size / 1_073_741_824d:0.00} GB", >= 1_048_576 => $"{size / 1_048_576d:0.0} MB", _ => $"{size / 1024d:0} KB" };
    private static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } }
}
