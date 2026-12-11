namespace YBackup;

public enum CompressionKind { Zip, None }
public enum CompressionLevel { Store, Fast, Balanced, Maximum }
public enum DatabaseEngine { None, SqlServer, MySql }
public enum BackupKind { Full, Differential, Incremental }
public enum BackupDestinationProvider { Local, OneDrive, GoogleDrive }

public sealed record BackupDestinationTarget(BackupDestinationProvider Provider, string? Destination = null);

public sealed record DatabaseBackupSelection(DatabaseEngine Engine, string ConnectionString, IReadOnlyList<string> DatabaseNames);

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
    string? PostScript = null,
    bool SendEmailOnCompletion = false,
    string? EmailRecipients = null,
    BackupDestinationProvider DestinationProvider = BackupDestinationProvider.Local,
    IReadOnlyList<string>? DatabaseNames = null,
    IReadOnlyList<string>? NonRecursiveSources = null,
    string? PreScriptArguments = null,
    string? PostScriptArguments = null,
    IReadOnlyList<BackupDestinationTarget>? AdditionalDestinations = null,
    IReadOnlyList<DatabaseBackupSelection>? DatabaseSelections = null,
    string? TaskFolderName = null);

public sealed record BackupFileIssue(string Path, string Error);

public sealed record OperationResult(bool Success, string Message, string? OutputPath = null, int? FileCount = null)
{
    public IReadOnlyList<BackupFileIssue> FileIssues { get; init; } = Array.Empty<BackupFileIssue>();
}

public sealed record ActivityEntry(DateTimeOffset Timestamp, string Level, string Operation, string Message, string? Path = null, Guid? DetailsId = null)
{
    public string TimestampText => Timestamp.LocalDateTime.ToString("dd/MM/yyyy HH:mm:ss");
}
