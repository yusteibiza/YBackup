using System.Security;

namespace YBackup.Services;

internal static class BackupFileErrors
{
    public static bool IsFileError(Exception ex) => ex is IOException or UnauthorizedAccessException or SecurityException;

    public static void Add(List<BackupFileIssue> issues, string path, Exception ex)
    {
        issues.Add(new BackupFileIssue(path, ex.Message));
        ActivityLog.Add($"No se pudo incluir «{path}» en la copia: {ex.Message}", "Error", "Archivo omitido", path);
    }

    public static string Describe(IReadOnlyList<BackupFileIssue> issues) => issues.Count == 0 ? "" :
        $"{Environment.NewLine}{Environment.NewLine}Archivos o carpetas omitidos ({issues.Count}):" +
        string.Concat(issues.Select(issue => $"{Environment.NewLine}• {issue.Path}: {issue.Error}"));

    public static async Task<string?> StageAsync(string source, string destination, List<BackupFileIssue> issues, CancellationToken ct)
    {
        var temporary = Path.Combine(destination, $".ybackup-file-{Guid.NewGuid():N}.tmp");
        try
        {
            await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, useAsync: true);
            await using var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, useAsync: true);
            await input.CopyToAsync(output, 131072, ct);
            return temporary;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (IsFileError(ex))
        {
            Add(issues, source, ex);
            TryDelete(temporary);
            return null;
        }
    }

    public static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
