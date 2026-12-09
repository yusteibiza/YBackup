using System.Text.Json;
using System.Security.Cryptography;

namespace YBackup.Services;

public sealed record ScheduledTask(Guid Id, string Name, string Frequency, string Time, bool Enabled);

public sealed record ScheduledBackup(Guid Id, string Name, BackupRequest Request, string Frequency, string Time, bool Enabled, DateTimeOffset CreatedAt = default, string? RunAsUser = null, int WeekdayMask = 0);
public sealed record ScheduledBackupExport(int Version, DateTimeOffset ExportedAt, IReadOnlyList<ScheduledBackup> Tasks);

public static class ScheduleService
{
    private static readonly string FilePath = Path.Combine(AppDataPaths.RootDirectory, "schedules.json");
    private static readonly string BackupFilePath = Path.Combine(AppDataPaths.RootDirectory, "scheduled-backups.json");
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
        List<ScheduledBackup> stored;
        try { stored = JsonSerializer.Deserialize<List<ScheduledBackup>>(File.ReadAllText(BackupFilePath)) ?? []; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return []; }
        var tasks = new List<ScheduledBackup>(stored.Count);
        foreach (var task in stored)
        {
            try { tasks.Add(TaskSecretProtector.Unprotect(task)); }
            catch (Exception ex) when (ex is CryptographicException or FormatException or System.ComponentModel.Win32Exception)
            {
                ActivityLog.Add($"No se pudo descifrar la conexión protegida de la tarea «{task.Name}»: {ex.Message}", "Error", "Programación");
            }
        }
        return tasks;
    }

    public static void AddBackup(ScheduledBackup task, string? windowsPassword = null)
    {
        var tasks = LoadBackups().ToList();
        if (tasks.Any(existing => existing.Id == task.Id)) throw new InvalidOperationException("Ya existe una tarea con ese identificador.");
        try
        {
            if (task.Enabled) WindowsTaskScheduler.Register(task, windowsPassword ?? "");
            else WindowsTaskScheduler.SaveTaskConfig(task);
            tasks.Add(task);
            SaveBackups(tasks);
        }
        catch { WindowsTaskScheduler.Remove(task.Id); throw; }
    }

    public static ScheduledBackup DuplicateBackup(Guid id, string? windowsPassword = null)
    {
        var tasks = LoadBackups().ToList();
        var original = tasks.FirstOrDefault(item => item.Id == id)
            ?? throw new InvalidOperationException("La tarea seleccionada ya no existe.");

        var baseName = $"{original.Name} (copia)";
        var name = baseName;
        var suffix = 2;
        while (tasks.Any(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
            name = $"{original.Name} (copia {suffix++})";

        var duplicate = original with
        {
            Id = Guid.NewGuid(),
            Name = name,
            Request = original.Request with { Name = name }
        };
        AddBackup(duplicate, windowsPassword);
        return duplicate;
    }

    public static void UpdateBackup(ScheduledBackup task, string? windowsPassword = null)
    {
        var tasks = LoadBackups().ToList();
        var index = tasks.FindIndex(existing => existing.Id == task.Id);
        if (index < 0) throw new InvalidOperationException("La tarea seleccionada ya no existe.");
        task = task with { CreatedAt = tasks[index].CreatedAt == default ? task.CreatedAt : tasks[index].CreatedAt };
        var previous = tasks[index];
        try
        {
            if (task.Enabled) WindowsTaskScheduler.Register(task, windowsPassword ?? "");
            else
            {
                WindowsTaskScheduler.Remove(task.Id);
                WindowsTaskScheduler.SaveTaskConfig(task);
            }
            tasks[index] = task;
            SaveBackups(tasks);
        }
        catch
        {
            try { WindowsTaskScheduler.SaveTaskConfig(previous); } catch { }
            throw;
        }
    }

    public static void SaveAfterElevatedRegistration(ScheduledBackup task, bool isNew)
    {
        var tasks = LoadBackups().ToList();
        var index = tasks.FindIndex(existing => existing.Id == task.Id);
        if (isNew && index >= 0) throw new InvalidOperationException("Ya existe una tarea con ese identificador.");
        if (!isNew && index < 0) throw new InvalidOperationException("La tarea seleccionada ya no existe.");
        if (index >= 0 && tasks[index].CreatedAt != default)
            task = task with { CreatedAt = tasks[index].CreatedAt };
        WindowsTaskScheduler.SaveTaskConfig(task);
        if (isNew) tasks.Add(task);
        else tasks[index] = task;
        SaveBackups(tasks);
    }

    public static void RemoveBackup(Guid id)
    {
        var task = LoadBackups().FirstOrDefault(item => item.Id == id);
        if (task is null) return;
        WindowsTaskScheduler.Remove(task.Id);
        SaveBackups(LoadBackups().Where(item => item.Id != id).ToList());
    }

    public static void SetBackupEnabled(Guid id, bool enabled, string? windowsPassword = null)
    {
        var tasks = LoadBackups().ToList();
        var index = tasks.FindIndex(item => item.Id == id);
        if (index < 0) return;
        var task = tasks[index] with { Enabled = enabled };
        if (enabled)
        {
            WindowsTaskScheduler.Register(task, windowsPassword ?? "");
            task = task with { RunAsUser = string.IsNullOrWhiteSpace(task.RunAsUser) ? System.Security.Principal.WindowsIdentity.GetCurrent().Name : task.RunAsUser };
        }
        else
        {
            WindowsTaskScheduler.Remove(task.Id);
            WindowsTaskScheduler.SaveTaskConfig(task);
        }
        tasks[index] = task;
        SaveBackups(tasks);
    }

    public static void RunNow(Guid id)
    {
        var task = LoadBackups().FirstOrDefault(item => item.Id == id) ?? throw new InvalidOperationException("La tarea seleccionada ya no existe.");
        WindowsTaskScheduler.SaveTaskConfig(task);
    }

    public static ScheduledBackupExport CreateExport(IEnumerable<Guid> taskIds)
    {
        var ids = taskIds.ToHashSet();
        if (ids.Count == 0) throw new InvalidOperationException("Selecciona al menos una tarea para exportar.");
        var tasks = LoadBackups().Where(task => ids.Contains(task.Id)).ToArray();
        if (tasks.Length != ids.Count) throw new InvalidOperationException("Una o varias tareas seleccionadas ya no existen.");
        // The export is portable and deliberately contains no reusable secrets.
        var safeTasks = tasks.Select(task => task with
        {
            Enabled = false,
            RunAsUser = null,
            Request = task.Request with { Password = null, ConnectionString = null, DatabaseSelections = task.Request.DatabaseSelections?.Select(selection => selection with { ConnectionString = "" }).ToArray() }
        }).ToArray();
        return new ScheduledBackupExport(1, DateTimeOffset.Now, safeTasks);
    }

    public static IReadOnlyList<ScheduledBackup> ImportExport(ScheduledBackupExport document)
    {
        if (document.Version != 1) throw new InvalidDataException("La versión del archivo de tareas no es compatible.");
        if (document.Tasks is null || document.Tasks.Count is < 1 or > 200) throw new InvalidDataException("El archivo debe contener entre 1 y 200 tareas.");
        var current = LoadBackups().ToList();
        var names = current.Select(task => task.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var imported = new List<ScheduledBackup>(document.Tasks.Count);
        foreach (var source in document.Tasks)
        {
            if (source is null || source.Request is null || string.IsNullOrWhiteSpace(source.Name)) throw new InvalidDataException("El archivo contiene una tarea incompleta.");
            var baseName = source.Name.Trim();
            var name = baseName;
            var suffix = 2;
            while (!names.Add(name)) name = $"{baseName} (importada {suffix++})";
            var request = source.Request with { Name = name, Password = null, ConnectionString = null, DatabaseSelections = source.Request.DatabaseSelections?.Select(selection => selection with { ConnectionString = "" }).ToArray() };
            imported.Add(source with
            {
                Id = Guid.NewGuid(), Name = name, Request = request, Enabled = false,
                RunAsUser = null, CreatedAt = DateTimeOffset.Now
            });
        }

        var savedConfigs = new List<Guid>();
        try
        {
            foreach (var task in imported)
            {
                WindowsTaskScheduler.SaveTaskConfig(task);
                savedConfigs.Add(task.Id);
            }
            SaveBackups(current.Concat(imported).ToList());
            return imported;
        }
        catch
        {
            foreach (var id in savedConfigs) WindowsTaskScheduler.Remove(id);
            throw;
        }
    }

    private static void SaveBackups(List<ScheduledBackup> tasks)
    {
        var directory = Path.GetDirectoryName(BackupFilePath)!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".scheduled-backups-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(tasks.Select(TaskSecretProtector.Protect), new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, BackupFilePath, overwrite: true);
        }
        finally { try { File.Delete(temporary); } catch (IOException) { } }
    }
}
