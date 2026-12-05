using System.Collections.ObjectModel;
using System.Text.Json;

namespace YBackup.Services;

public static class ActivityLog
{
    private static readonly string LogPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YBackup", "activity.jsonl");
    public static ObservableCollection<ActivityEntry> Entries { get; } = [];

    static ActivityLog()
    {
        try
        {
            if (!File.Exists(LogPath)) return;
            foreach (var line in File.ReadLines(LogPath).TakeLast(300))
                if (JsonSerializer.Deserialize<ActivityEntry>(line) is { } entry) Entries.Insert(0, entry);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
    }

    public static void Add(string message, string level = "Información", string operation = "Copia", string? path = null)
    {
        var entry = new ActivityEntry(DateTimeOffset.Now, level, operation, message, path);
        Entries.Insert(0, entry);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, JsonSerializer.Serialize(entry) + Environment.NewLine);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static async Task<string> ExportAsync(string? destination = null)
    {
        var path = destination ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"YBackup-log-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllLinesAsync(path, Entries.Select(e => $"[{e.TimestampText}] [{e.Level}] [{e.Operation}] {e.Message}"));
        return path;
    }

    public static async Task SendByEmailAsync(string recipient, string? attachmentPath = null)
    {
        var export = attachmentPath ?? await ExportAsync();
        var uri = new Uri($"mailto:{Uri.EscapeDataString(recipient)}?subject={Uri.EscapeDataString("Registro de YBackup")}&body={Uri.EscapeDataString($"Adjunto el registro de actividad de YBackup.\n\nArchivo: {export}")}");
        await Windows.System.Launcher.LaunchUriAsync(uri);
    }
}
