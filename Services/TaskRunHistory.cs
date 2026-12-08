using System.Text.Json;
using System.Threading;

namespace YBackup.Services;

public sealed record TaskRunRecord(
    Guid TaskId,
    string TaskName,
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    double DurationSeconds,
    string Outcome,
    string Summary,
    int? FilesProcessed,
    string? OutputPath)
{
    public Guid Id { get; init; } = Guid.NewGuid();
}

public static class TaskRunHistory
{
    private static readonly string FilePath = Path.Combine(AppDataPaths.RootDirectory, "task-run-history.json");
    private static readonly object SyncRoot = new();
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private static readonly string LockPath = FilePath + ".lock";

    public static IReadOnlyList<TaskRunRecord> GetForTask(Guid taskId)
    {
        lock (SyncRoot)
        using (AcquireProcessLock())
            return Load().Where(item => item.TaskId == taskId).OrderByDescending(item => item.StartedAt).ToArray();
    }

    public static IReadOnlyDictionary<Guid, DateTimeOffset> GetLastSuccessfulCompletions()
    {
        // History is published by replacing the file. A shared read sees a
        // complete snapshot and does not block the runner from replacing it.
        return Load()
            .Where(item => item.Outcome == "Correcta" && item.FinishedAt != default)
            .GroupBy(item => item.TaskId)
            .ToDictionary(group => group.Key, group => group.Max(item => item.FinishedAt));
    }

    public static void Add(TaskRunRecord record)
    {
        lock (SyncRoot)
        using (AcquireProcessLock())
        {
            var records = Load();
            records.Add(record);
            TaskRunRecord[] expired = [];
            if (records.Count > 5000)
            {
                expired = records.Take(records.Count - 5000).ToArray();
                records.RemoveRange(0, expired.Length);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var temporary = FilePath + $".{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(records, Options));
                File.Move(temporary, FilePath, overwrite: true);
                foreach (var old in expired) DeleteDetails(old.Id);
            }
            finally { try { File.Delete(temporary); } catch (IOException) { } }
        }
    }

    public static int RemoveForTask(Guid taskId, IEnumerable<Guid> runIds)
    {
        var selectedIds = runIds.ToHashSet();
        if (selectedIds.Count == 0) return 0;
        lock (SyncRoot)
        using (AcquireProcessLock())
        {
            var records = Load();
            var removedIds = records.Where(item => item.TaskId == taskId && selectedIds.Contains(item.Id)).Select(item => item.Id).ToArray();
            var removed = records.RemoveAll(item => item.TaskId == taskId && selectedIds.Contains(item.Id));
            if (removed > 0)
            {
                Save(records);
                foreach (var removedId in removedIds) DeleteDetails(removedId);
            }
            return removed;
        }
    }

    public static int ClearForTask(Guid taskId)
    {
        lock (SyncRoot)
        using (AcquireProcessLock())
        {
            var records = Load();
            var removedIds = records.Where(item => item.TaskId == taskId).Select(item => item.Id).ToArray();
            var removed = records.RemoveAll(item => item.TaskId == taskId);
            if (removed > 0)
            {
                Save(records);
                foreach (var removedId in removedIds) DeleteDetails(removedId);
            }
            return removed;
        }
    }

    private static void Save(List<TaskRunRecord> records)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var temporary = FilePath + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(records, Options));
            File.Move(temporary, FilePath, overwrite: true);
        }
        finally { try { File.Delete(temporary); } catch (IOException) { } }
    }

    private static List<TaskRunRecord> Load()
    {
        try
        {
            using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize<List<TaskRunRecord>>(stream) ?? [];
        }
        catch (FileNotFoundException) { return []; }
        catch (DirectoryNotFoundException) { return []; }
        catch (JsonException ex) { throw new InvalidDataException("El historial de ejecuciones no contiene JSON válido; se conserva el archivo para evitar perder datos.", ex); }
    }

    private static void DeleteDetails(Guid id)
    {
        var path = ExecutionDetailsLog.Find(id);
        if (path is null) return;
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static FileStream AcquireProcessLock()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var deadline = Environment.TickCount64 + 10_000;
        while (true)
        {
            try { return new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (Environment.TickCount64 < deadline) { Thread.Sleep(50); }
            catch (IOException ex) { throw new IOException("No se pudo acceder al historial porque otra ejecución lo está actualizando.", ex); }
        }
    }
}
