namespace YBackup.Services;

/// <summary>Buffered, per-execution file listing kept out of the general activity log.</summary>
public sealed class ExecutionDetailsLog : IDisposable
{
    private readonly object _gate = new();
    private readonly StreamWriter _writer;
    private bool _disposed;
    public Guid Id { get; }
    public string Path { get; }

    public ExecutionDetailsLog(Guid? id = null)
    {
        Id = id ?? Guid.NewGuid();
        var directory = System.IO.Path.Combine(AppDataPaths.RootDirectory, "ExecutionDetails");
        Directory.CreateDirectory(directory);
        Path = System.IO.Path.Combine(directory, $"{Id:N}.log");
        _writer = new StreamWriter(new FileStream(Path, FileMode.Create, FileAccess.Write, FileShare.Read, 65536, FileOptions.SequentialScan));
    }

    public void Append(string detail)
    {
        lock (_gate)
        {
            if (_disposed) return;
            try { _writer.WriteLine($"{DateTimeOffset.Now:dd/MM/yyyy HH:mm:ss}\t{detail}"); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            try { _writer.Flush(); } catch (IOException) { }
            _writer.Dispose();
        }
    }

    public static string? Find(Guid id)
    {
        var path = System.IO.Path.Combine(AppDataPaths.RootDirectory, "ExecutionDetails", $"{id:N}.log");
        return File.Exists(path) ? path : null;
    }
}
