namespace YBackup.Services;

public static class DestinationAvailability
{
    public static bool IsAccessible(string? path) => Check(path).Accessible;

    /// <summary>Confirms that the current task account can create and remove a file in an existing local destination.</summary>
    public static (bool Writable, string Message) CheckWritable(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return (false, "No se ha indicado una carpeta de destino.");
        string? probePath = null;
        try
        {
            var fullPath = Path.GetFullPath(path.Trim());
            if (LocalDestinationBinding.HasBinding(fullPath))
                fullPath = LocalDestinationBinding.Resolve(fullPath);
            if (!Directory.Exists(fullPath))
                return (false, "No encuentro esa carpeta. Comprueba que el disco esté conectado y que la carpeta exista.");

            probePath = Path.Combine(fullPath, $".ybackup-permission-check-{Guid.NewGuid():N}.tmp");
            using (new FileStream(probePath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            try { File.Delete(probePath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                return (false, $"Windows permitió crear un archivo de comprobación, pero no permitió borrarlo: {ex.Message}");
            }
            probePath = null;
            return (true, "La cuenta pudo crear y borrar un archivo de comprobación en esta carpeta.");
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException)
        {
            return (false, $"Windows no permitió comprobar si se puede guardar en esa carpeta: {ex.Message}");
        }
        finally
        {
            if (probePath is not null)
            {
                try { if (File.Exists(probePath)) File.Delete(probePath); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (System.Security.SecurityException) { }
            }
        }
    }

    public static (bool Accessible, string Message) Check(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return (false, "Carpeta no configurada.");
        try
        {
            var fullPath = Path.GetFullPath(path.Trim());
            if (LocalDestinationBinding.HasBinding(fullPath))
                fullPath = LocalDestinationBinding.Resolve(fullPath);
            if (!Directory.Exists(fullPath))
                return (false, "Ruta no disponible: carpeta ausente, unidad desconectada o cliente no iniciado.");

            using var entries = Directory.EnumerateFileSystemEntries(fullPath).GetEnumerator();
            _ = entries.MoveNext();
            return (true, "Ruta accesible localmente; la sincronización remota depende del cliente oficial.");
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException)
        {
            return (false, $"No se puede listar la carpeta: {ex.Message}");
        }
    }
}
