using System.Text.Json;

namespace YBackup.Services;

public static class Preferences
{
    private static readonly string PathName = Path.Combine(AppDataPaths.RootDirectory, "settings.json");
    private static readonly object Gate = new();
    private static Dictionary<string, string>? _values;
    private static Dictionary<string, string> Values
    {
        get
        {
            if (_values is not null) return _values;
            try { _values = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(PathName)) ?? []; }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { _values = []; }
            return _values;
        }
    }
    public static string Get(string key, string fallback) { lock (Gate) return Values.GetValueOrDefault(key, fallback); }
    public static void Set(string key, string value)
    {
        lock (Gate)
        {
            Values[key] = value;
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PathName)!);
            File.WriteAllText(PathName, JsonSerializer.Serialize(Values, new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    public static void Remove(params string[] keys)
    {
        lock (Gate)
        {
            var updated = new Dictionary<string, string>(Values);
            foreach (var key in keys) updated.Remove(key);
            if (updated.Count == Values.Count) return;
            File.WriteAllText(PathName, JsonSerializer.Serialize(updated, new JsonSerializerOptions { WriteIndented = true }));
            _values = updated;
        }
    }
}
