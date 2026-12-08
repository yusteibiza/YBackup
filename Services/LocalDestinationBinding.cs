using System.Text.Json;

namespace YBackup.Services;

/// <summary>Associates local backup folders with a marker stored at the root of their volume.</summary>
public static class LocalDestinationBinding
{
    public const string MarkerFileName = ".ybackup-volume.json";
    private const string PreferencesKey = "Destination.Local.Bindings";
    private static readonly object Gate = new();

    public const string IdentityModePreference = "Destination.Local.IdentityMode";
    public static string IdentityMode => Preferences.Get(IdentityModePreference, "Marker");

    public static bool HasBinding(string destination)
    {
        var fullPath = Normalize(destination);
        return GetBinding(fullPath) is not null;
    }

    private sealed record VolumeMarker(string Id);
    private sealed record DestinationBinding(string Mode, string? VolumeId, string VolumeLabel, string RelativePath);

    public static string? GetVolumeLabel(string destination)
    {
        try
        {
            var fullPath = Normalize(destination);
            return TryGetDriveRoot(fullPath, out var root) ? TryGetVolumeLabel(root) : null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    public static string Bind(string destination, string? requestedVolumeLabel = null)
    {
        var fullPath = Normalize(destination);
        if (!TryGetDriveRoot(fullPath, out var root)) return fullPath;
        Directory.CreateDirectory(fullPath);
        string? id = null;
        var volumeLabel = new DriveInfo(root).VolumeLabel;
        if (IdentityMode == "Marker")
        {
            var markerPath = Path.Combine(root, MarkerFileName);
            id = ReadMarker(markerPath) ?? CreateMarker(markerPath);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(requestedVolumeLabel))
                throw new InvalidOperationException("Escribe el nombre del volumen para identificar la unidad.");
            if (string.IsNullOrWhiteSpace(volumeLabel))
                throw new InvalidOperationException("La unidad no tiene nombre de volumen. Asígnale uno en el Explorador de archivos o elige «Archivo en la raíz» como sistema de control.");
            if (!string.Equals(requestedVolumeLabel.Trim(), volumeLabel, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"El nombre indicado («{requestedVolumeLabel.Trim()}») no coincide con el volumen de la carpeta seleccionada («{volumeLabel}»). Comprueba el nombre en el Explorador de archivos.");
            volumeLabel = requestedVolumeLabel.Trim();
        }
        var relative = Path.GetRelativePath(root, fullPath);
        SaveBinding(fullPath, new DestinationBinding(IdentityMode, id, volumeLabel, relative));
        return fullPath;
    }

    public static string Resolve(string destination)
    {
        var fullPath = Normalize(destination);
        if (!TryGetDriveRoot(fullPath, out var root)) return fullPath;

        var binding = GetBinding(fullPath);
        if (binding is null)
            return Bind(fullPath);

        var isCurrentVolume = binding.Mode == "Marker"
            ? string.Equals(TryReadMarker(Path.Combine(root, MarkerFileName)), binding.VolumeId, StringComparison.OrdinalIgnoreCase)
            : string.Equals(TryGetVolumeLabel(root), binding.VolumeLabel, StringComparison.OrdinalIgnoreCase);
        if (isCurrentVolume && Directory.Exists(fullPath))
            return fullPath;

        var matches = new List<string>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            string driveRoot;
            try
            {
                if (!drive.IsReady || drive.DriveType is not (DriveType.Fixed or DriveType.Removable)) continue;
                driveRoot = Path.GetFullPath(drive.RootDirectory.FullName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { continue; }

            var isMatch = binding.Mode == "Marker"
                ? string.Equals(TryReadMarker(Path.Combine(driveRoot, MarkerFileName)), binding.VolumeId, StringComparison.OrdinalIgnoreCase)
                : string.Equals(TryGetVolumeLabel(driveRoot), binding.VolumeLabel, StringComparison.OrdinalIgnoreCase);
            if (isMatch)
                matches.Add(driveRoot);
        }

        if (matches.Count == 1)
        {
            var resolved = Path.GetFullPath(Path.Combine(matches[0], binding.RelativePath));
            if (Directory.Exists(resolved)) return resolved;
            throw new DirectoryNotFoundException($"Se encontró el disco de copias ({matches[0]}), pero no existe la carpeta configurada «{binding.RelativePath}».");
        }

        if (matches.Count > 1)
            throw new IOException("Se encontró el identificador del disco en más de una unidad. Desconecta las copias duplicadas y vuelve a intentarlo.");

        var method = binding.Mode == "Marker" ? $"archivo {MarkerFileName}" : $"nombre de volumen «{binding.VolumeLabel}»";
        throw new DriveNotFoundException($"No se encuentra el disco que contiene las copias. YBackup buscó por {method} en las unidades disponibles. Conecta el disco original o vuelve a configurar el destino.");
    }

    private static string Normalize(string destination)
    {
        if (string.IsNullOrWhiteSpace(destination)) throw new ArgumentException("Indica una carpeta de destino.", nameof(destination));
        return Path.GetFullPath(destination.Trim());
    }

    private static bool TryGetDriveRoot(string path, out string root)
    {
        root = Path.GetPathRoot(path) ?? "";
        return root.Length >= 3 && root[1] == ':' && Path.DirectorySeparatorChar == '\\';
    }

    private static string? ReadMarker(string path)
    {
        if (!File.Exists(path)) return null;
        var marker = JsonSerializer.Deserialize<VolumeMarker>(File.ReadAllText(path));
        if (string.IsNullOrWhiteSpace(marker?.Id)) throw new InvalidDataException($"El archivo identificador del disco está dañado: {path}");
        return marker.Id;
    }

    private static string? TryReadMarker(string path)
    {
        try { return ReadMarker(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or JsonException or InvalidDataException) { return null; }
    }

    private static string? TryGetVolumeLabel(string root)
    {
        try { return new DriveInfo(root).VolumeLabel; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { return null; }
    }

    private static string CreateMarker(string path)
    {
        var id = Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(path, JsonSerializer.Serialize(new VolumeMarker(id), new JsonSerializerOptions { WriteIndented = true }));
            try { File.SetAttributes(path, FileAttributes.Hidden | FileAttributes.System); } catch (PlatformNotSupportedException) { }
            return id;
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new UnauthorizedAccessException($"YBackup no puede crear el identificador {MarkerFileName} en la raíz «{Path.GetPathRoot(path)}». Elige una unidad donde tu cuenta pueda escribir en la raíz.", ex);
        }
    }

    private static Dictionary<string, DestinationBinding> ReadBindings()
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, DestinationBinding>>(Preferences.Get(PreferencesKey, "{}"))
                ?? new(StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException) { return new(StringComparer.OrdinalIgnoreCase); }
    }

    private static DestinationBinding? GetBinding(string path)
    {
        lock (Gate)
        {
            var bindings = ReadBindings();
            return bindings.FirstOrDefault(pair => string.Equals(pair.Key, path, StringComparison.OrdinalIgnoreCase)).Value;
        }
    }

    private static void SaveBinding(string path, DestinationBinding binding)
    {
        lock (Gate)
        {
            var bindings = ReadBindings();
            foreach (var existing in bindings.Keys.Where(key => string.Equals(key, path, StringComparison.OrdinalIgnoreCase) && !string.Equals(key, path, StringComparison.Ordinal)).ToArray())
                bindings.Remove(existing);
            bindings[path] = binding;
            Preferences.Set(PreferencesKey, JsonSerializer.Serialize(bindings));
        }
    }
}
