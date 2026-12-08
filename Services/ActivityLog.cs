using System.Collections.ObjectModel;
using System.Net;
using System.Net.Mail;
using System.Text.Json;

namespace YBackup.Services;

public static class ActivityLog
{
    private static readonly string LogPath = Path.Combine(AppDataPaths.RootDirectory, "activity.jsonl");
    private static readonly string LockPath = LogPath + ".lock";
    private static readonly object SyncRoot = new();
    public static ObservableCollection<ActivityEntry> Entries { get; } = [];

    static ActivityLog()
    {
        try
        {
            using var processLock = AcquireProcessLock();
            if (!File.Exists(LogPath)) return;
            foreach (var line in ReadRecentLines(LogPath, 300))
                if (JsonSerializer.Deserialize<ActivityEntry>(line) is { } entry && !IsPerFileProgress(entry)) Entries.Insert(0, entry);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
    }

    public static void Add(string message, string level = "Información", string operation = "Copia", string? path = null, Guid? detailsId = null)
    {
        var entry = new ActivityEntry(DateTimeOffset.Now, level, operation, message, path, detailsId);
        // Per-file progress belongs in the execution details file, not in the
        // general activity feed. This also protects against future callers
        // accidentally reintroducing a row for every file or progress tick.
        if (IsPerFileProgress(entry)) return;
        lock (SyncRoot)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                using var processLock = AcquireProcessLock();
                var bytes = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(entry) + Environment.NewLine);
                using var stream = new FileStream(LogPath, FileMode.Append, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough);
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            Entries.Insert(0, entry);
        }
    }

    public static void ReloadRecent()
    {
        lock (SyncRoot)
        {
            using var processLock = AcquireProcessLock();
            if (!File.Exists(LogPath)) return;
            var recent = new List<ActivityEntry>();
            foreach (var line in ReadRecentLines(LogPath, 300))
                try { if (JsonSerializer.Deserialize<ActivityEntry>(line) is { } entry && !IsPerFileProgress(entry)) recent.Add(entry); }
                catch (JsonException) { }
            Entries.Clear();
            foreach (var entry in recent) Entries.Insert(0, entry);
        }
    }

    private static bool IsPerFileProgress(ActivityEntry entry) =>
        entry.Message.StartsWith("Copiando ", StringComparison.OrdinalIgnoreCase) ||
        entry.Message.StartsWith("Comprimiendo ", StringComparison.OrdinalIgnoreCase) ||
        entry.Message.StartsWith("Añadiendo ", StringComparison.OrdinalIgnoreCase) ||
        entry.Message.StartsWith("Guardando cambio:", StringComparison.OrdinalIgnoreCase) ||
        entry.Message.Contains("sigue en curso", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<string> ReadRecentLines(string path, int maximum)
    {
        // Read backwards so a multi-gigabyte JSONL history does not get buffered by TakeLast.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, FileOptions.SequentialScan);
        var buffer = new byte[65536];
        var lines = new List<string>(maximum);
        long position = stream.Length;
        var pending = new List<byte>();
        while (position > 0 && lines.Count < maximum)
        {
            var count = (int)Math.Min(buffer.Length, position);
            position -= count;
            stream.Position = position;
            stream.ReadExactly(buffer.AsSpan(0, count));
            for (var i = count - 1; i >= 0 && lines.Count < maximum; i--)
            {
                var value = buffer[i];
                if (value == (byte)'\n')
                {
                    if (pending.Count > 0)
                    {
                        pending.Reverse();
                        var line = System.Text.Encoding.UTF8.GetString(pending.ToArray()).TrimEnd('\r');
                        if (!IsProgressLine(line)) lines.Add(line);
                        pending.Clear();
                    }
                }
                else pending.Add(value);
            }
        }
        if (lines.Count < maximum && pending.Count > 0)
        {
            pending.Reverse();
            var line = System.Text.Encoding.UTF8.GetString(pending.ToArray()).TrimEnd('\r');
            if (!IsProgressLine(line)) lines.Add(line);
        }
        lines.Reverse();
        return lines;
    }

    private static bool IsProgressLine(string line)
    {
        return line.Contains("\"Message\":\"Copiando ", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("\"Message\":\"Comprimiendo ", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("\"Message\":\"Añadiendo ", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("\"Message\":\"Guardando cambio:", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("sigue en curso", StringComparison.OrdinalIgnoreCase);
    }

    public static void Clear()
    {
        lock (SyncRoot)
        {
            using var processLock = AcquireProcessLock();
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.WriteAllText(LogPath, string.Empty);
            Entries.Clear();
        }
    }

    public static async Task<string> ExportAsync(string? destination = null)
    {
        var path = destination ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"YBackup-log-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string[] lines;
        lock (SyncRoot) lines = Entries.Select(e => $"[{e.TimestampText}] [{e.Level}] [{e.Operation}] {e.Message}").ToArray();
        await File.WriteAllLinesAsync(path, lines);
        return path;
    }

    public static async Task SendByEmailAsync(string recipient, string server, int port, string sender, string username, string password, bool enableSsl, string attachmentPath)
    {
        if (string.IsNullOrWhiteSpace(server)) throw new ArgumentException("Indica el servidor SMTP.", nameof(server));
        if (port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(port), "El puerto SMTP debe estar entre 1 y 65535.");
        if (!File.Exists(attachmentPath)) throw new FileNotFoundException("No se encuentra el registro que se va a adjuntar.", attachmentPath);
        using var message = new MailMessage(new MailAddress(sender.Trim()), new MailAddress(recipient.Trim()))
        {
            Subject = "Registro de YBackup",
            Body = "Se adjunta el registro de actividad exportado desde YBackup."
        };
        message.Attachments.Add(new Attachment(attachmentPath));
#pragma warning disable SYSLIB0014
        using var client = new SmtpClient(server.Trim(), port)
        {
            EnableSsl = enableSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            UseDefaultCredentials = false,
            Timeout = 30000
        };
#pragma warning restore SYSLIB0014
        if (!string.IsNullOrWhiteSpace(username)) client.Credentials = new NetworkCredential(username.Trim(), password);
        try
        {
            await client.SendMailAsync(message);
            Add($"Registro enviado a {recipient.Trim()}.", "Información", "Correo", attachmentPath);
        }
        catch (SmtpException ex)
        {
            Add($"No se pudo enviar el registro por SMTP: {ex.Message}", "Error", "Correo", attachmentPath);
            throw;
        }
    }

    private static FileStream AcquireProcessLock()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
        var deadline = Environment.TickCount64 + 10_000;
        while (true)
        {
            try { return new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (Environment.TickCount64 < deadline) { Thread.Sleep(50); }
            catch (IOException ex) { throw new IOException("No se pudo acceder al registro porque otra ejecución lo está actualizando.", ex); }
        }
    }
}
