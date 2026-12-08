using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace YBackup.Services;

internal static class TaskSecretProtector
{
    private const string Prefix = "YBACKUP-DPAPI:";
    private const uint UiForbidden = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Length;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, uint flags, out DataBlob output);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref DataBlob input, out IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, uint flags, out DataBlob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    public static ScheduledBackup Protect(ScheduledBackup task)
    {
        var connectionString = ProtectOptional(task.Request.ConnectionString);
        var password = ProtectOptional(task.Request.Password);
        var selections = task.Request.DatabaseSelections?.Select(selection => selection with { ConnectionString = ProtectOptional(selection.ConnectionString)! }).ToArray();
        if (connectionString == task.Request.ConnectionString && password == task.Request.Password && SelectionsEqual(selections, task.Request.DatabaseSelections)) return task;
        return task with { Request = task.Request with { ConnectionString = connectionString, Password = password, DatabaseSelections = selections } };
    }

    public static ScheduledBackup Unprotect(ScheduledBackup task)
    {
        var connectionString = UnprotectOptional(task.Request.ConnectionString);
        var password = UnprotectOptional(task.Request.Password);
        var selections = task.Request.DatabaseSelections?.Select(selection => selection with { ConnectionString = UnprotectOptional(selection.ConnectionString)! }).ToArray();
        if (connectionString == task.Request.ConnectionString && password == task.Request.Password && SelectionsEqual(selections, task.Request.DatabaseSelections)) return task;
        return task with { Request = task.Request with { ConnectionString = connectionString, Password = password, DatabaseSelections = selections } };
    }

    private static bool SelectionsEqual(IReadOnlyList<DatabaseBackupSelection>? first, IReadOnlyList<DatabaseBackupSelection>? second) =>
        first is null ? second is null : second is not null && first.SequenceEqual(second);

    private static string? ProtectOptional(string? value)
        => string.IsNullOrWhiteSpace(value) || value.StartsWith(Prefix, StringComparison.Ordinal) ? value : ProtectValue(value);

    private static string? UnprotectOptional(string? value)
        => string.IsNullOrWhiteSpace(value) || !value.StartsWith(Prefix, StringComparison.Ordinal) ? value : UnprotectValue(value);

    public static string ProtectValue(string value)
    {
        if (value.StartsWith(Prefix, StringComparison.Ordinal)) return value;
        return Prefix + Convert.ToBase64String(Transform(value, protect: true));
    }

    public static string UnprotectValue(string value)
    {
        if (!value.StartsWith(Prefix, StringComparison.Ordinal)) return value;
        var encrypted = Convert.FromBase64String(value[Prefix.Length..]);
        return Encoding.UTF8.GetString(Transform(encrypted, protect: false));
    }

    private static byte[] Transform(string value, bool protect) => Transform(Encoding.UTF8.GetBytes(value), protect);

    private static byte[] Transform(byte[] inputBytes, bool protect)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Las credenciales de tareas se protegen mediante DPAPI de Windows.");
        var inputPointer = Marshal.AllocHGlobal(inputBytes.Length);
        Marshal.Copy(inputBytes, 0, inputPointer, inputBytes.Length);
        var input = new DataBlob { Length = inputBytes.Length, Data = inputPointer };
        DataBlob output = default;
        IntPtr description = IntPtr.Zero;
        try
        {
            var succeeded = protect
                ? CryptProtectData(ref input, "YBackup task connection", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output)
                : CryptUnprotectData(ref input, out description, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output);
            if (!succeeded) throw new Win32Exception(Marshal.GetLastWin32Error(), "No se pudo proteger o descifrar la conexión de base de datos de la tarea.");
            var result = new byte[output.Length];
            Marshal.Copy(output.Data, result, 0, output.Length);
            return result;
        }
        finally
        {
            if (output.Data != IntPtr.Zero) LocalFree(output.Data);
            Marshal.FreeHGlobal(inputPointer);
            if (description != IntPtr.Zero) LocalFree(description);
        }
    }
}
