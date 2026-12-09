namespace YBackup.Services;

public static class BackupExecutionService
{
    public static async Task<OperationResult> CreateAsync(BackupRequest request, Action<string>? progress = null, CancellationToken ct = default)
    {
        if (request.DatabaseSelections is { Count: > 0 } selections)
        {
            if (selections.Any(selection => selection.Engine == DatabaseEngine.None || string.IsNullOrWhiteSpace(selection.ConnectionString) || selection.DatabaseNames is not { Count: > 0 }))
                return new(false, "La tarea contiene una selección de base de datos incompleta. Edita la tarea y vuelve a añadir sus servidores y bases.");
            var results = new List<OperationResult>();
            var failures = new List<string>();
            if (request.Sources.Count > 0)
            {
                var fileRequest = request with
                {
                    DatabaseEngine = DatabaseEngine.None,
                    ConnectionString = null,
                    DatabaseName = null,
                    DatabaseNames = null,
                    DatabaseSelections = null,
                    SourceLocation = request.Sources[0]
                };
                progress?.Invoke("Creando la copia de archivos y carpetas…");
                var fileResult = await CreateAsync(fileRequest, progress, ct);
                results.Add(fileResult);
                if (!fileResult.Success) failures.Add($"Archivos y carpetas: {fileResult.Message}");
            }

            foreach (var selection in selections)
            foreach (var databaseName in selection.DatabaseNames.Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                var serverLabel = GetDatabaseServerLabel(selection);
                var databaseRequest = request with
                {
                    Name = $"{request.Name}-{selection.Engine}-{serverLabel}",
                    Sources = Array.Empty<string>(),
                    NonRecursiveSources = Array.Empty<string>(),
                    SourceLocation = null,
                    DatabaseEngine = selection.Engine,
                    ConnectionString = selection.ConnectionString,
                    DatabaseName = databaseName,
                    DatabaseNames = null,
                    DatabaseSelections = null
                };
                progress?.Invoke($"Creando copia de {selection.Engine} · {databaseName} en {serverLabel}…");
                var databaseResult = await CreateAsync(databaseRequest, progress, ct);
                results.Add(databaseResult);
                if (!databaseResult.Success) failures.Add($"{selection.Engine} · {serverLabel} · {databaseName}: {databaseResult.Message}");
            }

            var outputs = results.Where(result => !string.IsNullOrWhiteSpace(result.OutputPath)).ToArray();
            var totalCount = results.All(result => result.FileCount is not null) ? results.Sum(result => result.FileCount!.Value) : (int?)null;
            var message = failures.Count == 0
                ? $"Se completaron correctamente {results.Count} elementos de copia (archivos/carpetas y bases de datos)."
                : $"Se completaron {results.Count - failures.Count} de {results.Count} elementos. {string.Join(" ", failures)}";
            var fileIssues = results.SelectMany(result => result.FileIssues).ToArray();
            return new(failures.Count == 0, message + BackupFileErrors.Describe(fileIssues), outputs.FirstOrDefault()?.OutputPath, totalCount) { FileIssues = fileIssues };
        }

        if (request.DatabaseEngine != DatabaseEngine.None && request.Sources.Count > 0)
        {
            if (request.Kind != BackupKind.Full)
                return new(false, "Las tareas que incluyen una base de datos adicional deben ser completas. Crea una copia completa para combinar archivos y bases de datos.");

            var fileRequest = request with
            {
                DatabaseEngine = DatabaseEngine.None,
                ConnectionString = null,
                DatabaseName = null,
                DatabaseNames = null,
                SourceLocation = request.Sources[0]
            };
            var databaseRequest = request with
            {
                Sources = Array.Empty<string>(),
                NonRecursiveSources = Array.Empty<string>(),
                SourceLocation = null
            };

            progress?.Invoke("Creando la copia de archivos y carpetas…");
            var files = await CreateAsync(fileRequest, progress, ct);
            progress?.Invoke("Creando la copia de la base de datos…");
            var database = await CreateAsync(databaseRequest, progress, ct);
            var outputs = new[] { files, database }.Where(result => !string.IsNullOrWhiteSpace(result.OutputPath)).ToArray();
            var summary = $"Archivos y carpetas: {(files.Success ? "correcta" : "fallida")}. {files.Message}{Environment.NewLine}{Environment.NewLine}Base de datos: {(database.Success ? "correcta" : "fallida")}. {database.Message}";
            return new(files.Success && database.Success, summary, outputs.FirstOrDefault()?.OutputPath, SumFileCounts(files.FileCount, database.FileCount)) { FileIssues = files.FileIssues };
        }

        // Database multi-select returns an aggregate result, so fan each
        // database archive out separately when the request has extra targets.
        if (request.AdditionalDestinations is { Count: > 0 } && request.DatabaseNames is { Count: > 0 })
        {
            var completed = new List<OperationResult>();
            var failed = new List<string>();
            foreach (var databaseName in request.DatabaseNames.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                var databaseResult = await CreateAsync(request with { DatabaseName = databaseName, DatabaseNames = null }, progress, ct);
                if (databaseResult.Success) completed.Add(databaseResult);
                else failed.Add($"{databaseName}: {databaseResult.Message}");
            }
            var summary = failed.Count == 0
                ? $"Se crearon y distribuyeron {completed.Count} copias de bases de datos."
                : $"Se completaron {completed.Count} de {request.DatabaseNames.Count} copias de bases de datos. {string.Join(" ", failed)}";
            return new(failed.Count == 0, summary, completed.FirstOrDefault()?.OutputPath,
                completed.All(result => result.FileCount is not null) ? completed.Sum(result => result.FileCount!.Value) : null)
            { FileIssues = completed.SelectMany(result => result.FileIssues).ToArray() };
        }

        if (request.AdditionalDestinations is { Count: > 0 } additionalDestinations)
        {
            var primaryRequest = request with { AdditionalDestinations = null };
            var primary = await CreateAsync(primaryRequest, progress, ct);
            if (!primary.Success || string.IsNullOrWhiteSpace(primary.OutputPath)) return primary;

            var delivered = new List<string>();
            var failures = new List<string>();
            foreach (var target in additionalDestinations
                .Where(target => target.Provider != request.DestinationProvider || target.Provider == BackupDestinationProvider.Local && !SamePath(target.Destination, request.Destination))
                .DistinctBy(target => target.Provider == BackupDestinationProvider.Local
                    ? $"Local:{NormalizePath(target.Destination)}"
                    : target.Provider.ToString(), StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                var label = target.Provider switch
                {
                    BackupDestinationProvider.Local => "disco local",
                    BackupDestinationProvider.OneDrive => "OneDrive",
                    _ => "Google Drive"
                };
                try
                {
                    progress?.Invoke($"Copiando el archivo terminado a {label}…");
                    if (target.Provider == BackupDestinationProvider.Local)
                    {
                        if (string.IsNullOrWhiteSpace(target.Destination)) throw new InvalidOperationException("Indica la carpeta local del destino adicional.");
                        var localFolder = LocalDestinationBinding.Resolve(target.Destination);
                        Directory.CreateDirectory(localFolder);
                        var localArchive = Path.Combine(localFolder, Path.GetFileName(primary.OutputPath));
                        if (!SamePath(localArchive, primary.OutputPath)) File.Copy(primary.OutputPath, localArchive, overwrite: false);

                        var stateName = SafeFilePart(request.Name);
                        var primaryState = Path.Combine(Path.GetDirectoryName(primary.OutputPath)!, $".{stateName}.ybackup-state.json");
                        if (request.Kind != BackupKind.Full && File.Exists(primaryState))
                            File.Copy(primaryState, Path.Combine(localFolder, Path.GetFileName(primaryState)), overwrite: true);

                        var retentionName = request.DatabaseEngine == DatabaseEngine.None
                            ? stateName
                            : $"{stateName}-{SafeFilePart(request.DatabaseName ?? "base de datos")}";
                        if (primary.FileIssues.Count == 0) BackupService.ApplyRetention(localFolder, retentionName, request.RetentionCount);
                        delivered.Add($"disco local ({localFolder})");
                        ActivityLog.Add($"La copia «{request.Name}» también se guardó en «{localFolder}».", "Información", "Copia en destino adicional", localArchive);
                    }
                    else
                    {
                        var extraCloudProvider = target.Provider == BackupDestinationProvider.OneDrive ? CloudProvider.OneDrive : CloudProvider.GoogleDrive;
                        if (!CloudStorageService.IsConnected(extraCloudProvider)) throw new InvalidOperationException($"Conecta tu cuenta de {CloudStorageService.ProviderName(extraCloudProvider)} en Destinos.");
                        await CloudStorageService.UploadAsync(extraCloudProvider, primary.OutputPath, ct);
                        var cloudPath = CloudStorageService.GetDestinationPath(extraCloudProvider);
                        try { if (primary.FileIssues.Count == 0) await CloudStorageService.SyncRetentionAsync(extraCloudProvider, request.Name, Path.GetDirectoryName(primary.OutputPath)!, ct); }
                        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException)
                        {
                            ActivityLog.Add($"El archivo se envió a {label}, pero no se pudo sincronizar la retención remota: {ex.Message}", "Error", "Retención en nube", primary.OutputPath);
                        }
                        delivered.Add($"{label} ({cloudPath})");
                        ActivityLog.Add($"La copia «{request.Name}» también se subió a {label} en «{cloudPath}».", "Información", "Copia en destino adicional", primary.OutputPath);
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or System.Security.SecurityException or HttpRequestException or System.Text.Json.JsonException)
                {
                    failures.Add($"{label}: {ex.Message}");
                    ActivityLog.Add($"No se pudo copiar «{request.Name}» al destino adicional {label}: {ex.Message}", "Error", "Copia en destino adicional", primary.OutputPath);
                }
            }

            var message = failures.Count == 0
                ? $"Copia creada correctamente. Destino principal: {DescribePrimary(request)}. Copias adicionales: {string.Join(", ", delivered)}."
                : $"La copia principal se creó correctamente, pero falló uno o más destinos adicionales. Completados: {string.Join(", ", delivered)}. Errores: {string.Join("; ", failures)}";
            return new(failures.Count == 0, message + BackupFileErrors.Describe(primary.FileIssues), primary.OutputPath, primary.FileCount) { FileIssues = primary.FileIssues };
        }

        if (request.DestinationProvider == BackupDestinationProvider.Local)
        {
            try
            {
                var resolved = LocalDestinationBinding.Resolve(request.Destination);
                return await CreateLocalAsync(request with { Destination = resolved }, progress, ct);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
            {
                return new(false, ex.Message);
            }
        }

        var provider = request.DestinationProvider == BackupDestinationProvider.OneDrive ? CloudProvider.OneDrive : CloudProvider.GoogleDrive;
        if (!CloudStorageService.IsConnected(provider))
            return new(false, $"Conecta tu cuenta de {CloudStorageService.ProviderName(provider)} en Destinos antes de crear la copia.");
        var stage = request.DatabaseEngine == DatabaseEngine.SqlServer
            ? Preferences.Get("Database.SqlServerStagingPath", "")
            : CloudStorageService.StageDirectory(provider);
        if (string.IsNullOrWhiteSpace(stage))
            return new(false, "Para subir una copia SQL Server a la nube, configura primero una carpeta temporal UNC en Ajustes. El servicio SQL Server necesita permiso de escritura en ese recurso y la cuenta de la tarea necesita permiso de lectura.");
        if (request.DatabaseEngine == DatabaseEngine.SqlServer)
        {
            if (!DestinationAvailability.Check(stage).Accessible)
                return new(false, $"El staging temporal no está accesible desde este equipo: {stage}. Configura una carpeta UNC disponible para la cuenta de la tarea.");
        }
        else Directory.CreateDirectory(stage);
        var localRequest = request with { Destination = stage, DestinationProvider = BackupDestinationProvider.Local };
        progress?.Invoke($"Preparando copia local antes de subirla a {CloudStorageService.ProviderName(provider)}…");
        var result = await CreateLocalAsync(localRequest, progress, ct);
        if (!result.Success || string.IsNullOrWhiteSpace(result.OutputPath)) return result;
        try
        {
            progress?.Invoke($"Subiendo {Path.GetFileName(result.OutputPath)} a {CloudStorageService.ProviderName(provider)}…");
            await CloudStorageService.UploadAsync(provider, result.OutputPath, ct);
            var cloudPath = CloudStorageService.GetDestinationPath(provider);
            ActivityLog.Add($"Copia «{request.Name}» subida correctamente a {CloudStorageService.ProviderName(provider)} en «{cloudPath}». Archivo: {Path.GetFileName(result.OutputPath)}.", "Información", "Copia en nube", result.OutputPath);
            try { if (result.FileIssues.Count == 0) await CloudStorageService.SyncRetentionAsync(provider, request.Name, stage, ct); }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                ActivityLog.Add($"La copia se subió correctamente, pero no se pudo sincronizar la retención remota: {ex.Message}", "Error", "Retención en nube", result.OutputPath);
            }
            return new(true, $"La copia se ha subido correctamente a {CloudStorageService.ProviderName(provider)} en «{cloudPath}»." + BackupFileErrors.Describe(result.FileIssues), result.OutputPath, result.FileCount) { FileIssues = result.FileIssues };
        }
        catch (OperationCanceledException)
        {
            try { File.Delete(result.OutputPath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            ResetDifferentialState(request, stage);
            ActivityLog.Add($"La subida de «{request.Name}» se canceló por el usuario.", "Información", "Copia en nube", result.OutputPath);
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            ResetDifferentialState(request, stage);
            ActivityLog.Add($"La copia se creó localmente, pero no se pudo subir a {CloudStorageService.ProviderName(provider)}: {ex.Message}", "Error", "Copia en nube", result.OutputPath);
            return new(false, $"No se pudo subir la copia a {CloudStorageService.ProviderName(provider)}. Consulta el registro de actividad para ver el error." + (request.Kind != BackupKind.Full ? " La próxima copia incremental o diferencial deberá iniciarse con una copia completa." : ""));
        }
    }

    private static int? SumFileCounts(int? first, int? second) => first is null || second is null ? null : first.Value + second.Value;

    private static string GetDatabaseServerLabel(DatabaseBackupSelection selection)
    {
        try
        {
            if (selection.Engine == DatabaseEngine.SqlServer)
                return SafeFilePart(new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(selection.ConnectionString).DataSource);
            return SafeFilePart(new MySqlConnector.MySqlConnectionStringBuilder(selection.ConnectionString).Server);
        }
        catch (ArgumentException) { return selection.Engine.ToString(); }
    }

    private static string DescribePrimary(BackupRequest request) => request.DestinationProvider switch
    {
        BackupDestinationProvider.OneDrive => "OneDrive",
        BackupDestinationProvider.GoogleDrive => "Google Drive",
        _ => request.Destination
    };

    private static string SafeFilePart(string value)
    {
        var safe = string.Concat(value.Split(Path.GetInvalidFileNameChars())).Trim();
        return string.IsNullOrWhiteSpace(safe) ? "Copia" : safe;
    }

    private static string NormalizePath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        try { return Path.GetFullPath(value).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { return value.Trim(); }
    }

    private static bool SamePath(string? first, string? second) => string.Equals(NormalizePath(first), NormalizePath(second), StringComparison.OrdinalIgnoreCase);

    private static Task<OperationResult> CreateLocalAsync(BackupRequest request, Action<string>? progress, CancellationToken ct) =>
        request.Kind != BackupKind.Full
            ? DifferentialBackupService.CreateAsync(request, progress, ct)
            : request.DatabaseEngine != DatabaseEngine.None
                ? DatabaseBackupService.CreateAsync(request, progress, ct)
                : BackupService.CreateAsync(request, progress, ct);

    private static void ResetDifferentialState(BackupRequest request, string stage)
    {
        if (request.Kind == BackupKind.Full) return;
        var name = string.Concat(request.Name.Split(Path.GetInvalidFileNameChars())).Trim();
        if (string.IsNullOrWhiteSpace(name)) name = "Copia";
        try { File.Delete(Path.Combine(stage, $".{name}.ybackup-state.json")); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
