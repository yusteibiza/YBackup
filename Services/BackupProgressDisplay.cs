namespace YBackup.Services;

internal static class BackupProgressDisplay
{
    public static string? CurrentItem(string message)
    {
        foreach (var prefix in new[] { "Añadiendo ", "Comprimiendo ", "Copiando " })
            if (message.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return "Archivo actual: " + TrimProgressSuffix(message[prefix.Length..]);

        const string changedFilePrefix = "Guardando cambio: ";
        if (message.StartsWith(changedFilePrefix, StringComparison.OrdinalIgnoreCase))
            return "Archivo actual: " + TrimProgressSuffix(message[changedFilePrefix.Length..]);

        foreach (var prefix in new[] { "Exportando base de datos ", "Respaldando base de datos ", "Creando copia SQL Server de " })
            if (message.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return "Base de datos actual: " + TrimProgressSuffix(message[prefix.Length..]);

        return null;
    }

    private static string TrimProgressSuffix(string value) => value.Trim().TrimEnd('…', '.');
}
