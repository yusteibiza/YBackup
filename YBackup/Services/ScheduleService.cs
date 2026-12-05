using System.Text.Json;

namespace YBackup.Services;

public sealed record ScheduledTask(Guid Id, string Name, string Frequency, string Time, bool Enabled);

public sealed record ScheduledBackup(Guid Id, string Name, BackupRequest Request, string Frequency, string Time, bool Enabled);

public static class ScheduleService
{
    private static readonly string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YBackup", "schedules.json");
    private static readonly string BackupFilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YBackup", "scheduled-backups.json");
    public static IReadOnlyList<ScheduledTask> Load()
    {
        try { return JsonSerializer.Deserialize<List<ScheduledTask>>(File.ReadAllText(FilePath)) ?? []; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }
    public static void Add(ScheduledTask task) { var list = Load().ToList(); list.Add(task); Save(list); }
    public static void Remove(Guid id) { Save(Load().Where(item => item.Id != id).ToList()); }
    private static void Save(List<ScheduledTask> tasks)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(tasks, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static IReadOnlyList<ScheduledBackup> LoadBackups()
    {
        try { return JsonSerializer.Deserialize<List<ScheduledBackup>>(File.ReadAllText(BackupFilePath)) ?? []; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }

    public static void AddBackup(ScheduledBackup task)
    {
        var tasks = LoadBackups().ToList();
        tasks.Add(task);
        SaveBackups(tasks);
        try { if (task.Enabled) WindowsTaskScheduler.Register(task); }
        catch { SaveBackups(tasks.Where(existing => existing.Id != task.Id).ToList()); throw; }
    }

    public static void RemoveBackup(Guid id)
    {
        var task = LoadBackups().FirstOrDefault(item => item.Id == id);
        if (task is null) return;
        WindowsTaskScheduler.Remove(task.Id);
        SaveBackups(LoadBackups().Where(item => item.Id != id).ToList());
    }

    public static void SetBackupEnabled(Guid id, bool enabled)
    {
        var tasks = LoadBackups().ToList();
        var index = tasks.FindIndex(item => item.Id == id);
        if (index < 0) return;
        var task = tasks[index] with { Enabled = enabled };
        if (enabled) WindowsTaskScheduler.Register(task); else WindowsTaskScheduler.Remove(task.Id);
        tasks[index] = task;
        SaveBackups(tasks);
    }

    private static void SaveBackups(List<ScheduledBackup> tasks)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(BackupFilePath)!);
        File.WriteAllText(BackupFilePath, JsonSerializer.Serialize(tasks, new JsonSerializerOptions { WriteIndented = true }));
    }
}
