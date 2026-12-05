namespace YBackup;

public enum CompressionKind { Zip, None }
public enum CompressionLevel { Store, Fast, Balanced, Maximum }
public enum DatabaseEngine { None, SqlServer, MySql }
public enum BackupKind { Full, Differential }

public sealed record BackupRequest(
    string Name,
    IReadOnlyList<string> Sources,
    string Destination,
    CompressionKind Compression,
    CompressionLevel Level,
    string? Password,
    DatabaseEngine DatabaseEngine = DatabaseEngine.None,
    string? ConnectionString = null,
    string? DatabaseName = null,
    string? SourceLocation = null,
    BackupKind Kind = BackupKind.Full,
    int RetentionCount = 10,
    string? PreScript = null,
    string? PostScript = null);

public sealed record OperationResult(bool Success, string Message, string? OutputPath = null);

public sealed record ActivityEntry(DateTimeOffset Timestamp, string Level, string Operation, string Message, string? Path = null)
{
    public string TimestampText => Timestamp.LocalDateTime.ToString("dd/MM/yyyy HH:mm:ss");
}
