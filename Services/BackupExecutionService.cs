namespace YBackup.Services;

public static class BackupExecutionService
{
    public static async Task<OperationResult> CreateAsync(BackupRequest request, Action<string>? progress = null, CancellationToken ct = default)
    {
        if (request.DatabaseSelections is { Count: > 0 } selections)
        {
            var results = new List<OperationResult>();
            var failures = new List<string>();
            var totalItems = 0;
            if (request.Sources.Count > 0)
            {
                totalItems++;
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
                var fileResult = await RunIsolatedAsync(() => CreateAsync(fileRequest, progress, ct), "Archivos y carpetas", request.Destination, ct);
                results.Add(fileResult);
                if (!fileResult.Success) failures.Add($"Archivos y carpetas: {fileResult.Message}");
            }

            foreach (var selection in selections)
            {
                if (selection.Engine == DatabaseEngine.None || string.IsNullOrWhiteSpace(selection.ConnectionString) || selection.DatabaseNames is not { Count: > 0 })
                {
                    totalItems++;
                    failures.Add("Base de datos: la selección está incompleta. Se omitió este servidor; revisa la tarea.");
                    ActivityLog.Add("Se omitió una selección de base de datos incompleta.", "Error", "Copia de base de datos");
                    continue;
                }

                var names = selection.DatabaseNames.Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if (names.Length == 0)
                {
                    totalItems++;
                    failures.Add($"{selection.Engine}: no hay bases de datos válidas seleccionadas.");
                    ActivityLog.Add($"No hay bases de datos válidas seleccionadas para {selection.Engine}.", "Error", "Copia de base de datos");
                    continue;
                }

                foreach (var databaseName in names)
                {
                    ct.ThrowIfCancellationRequested();
                    totalItems++;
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
                    var databaseResult = await RunIsolatedAsync(() => CreateAsync(databaseRequest, progress, ct), $"{selection.Engine} · {serverLabel} · {databaseName}", request.Destination, ct);
                    results.Add(databaseResult);
                    if (!databaseResult.Success) failures.Add($"{selection.Engine} · {serverLabel} · {databaseName}: {databaseResult.Message}");
                }
            }

            var outputs = results.Where(result => !string.IsNullOrWhiteSpace(result.OutputPath)).ToArray();
            var totalCount = results.All(result => result.FileCount is not null) ? results.Sum(result => result.FileCount!.Value) : (int?)null;
            var completedItems = results.Count(result => result.Success);
            var message = failures.Count == 0
                ? $"Se completaron correctamente {completedItems} elementos de copia (archivos/carpetas y bases de datos)."
                : $"Se completaron {completedItems} de {totalItems} elementos. {string.Join(" ", failures)}";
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
            var files = await RunIsolatedAsync(() => CreateAsync(fileRequest, progress, ct), "Archivos y carpetas", request.Destination, ct);
            progress?.Invoke("Creando la copia de la base de datos…");
            var database = await RunIsolatedAsync(() => CreateAsync(databaseRequest, progress, ct), "Base de datos", request.Destination, ct);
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
                var databaseResult = await RunIsolatedAsync(() => CreateAsync(request with { DatabaseName = databaseName, DatabaseNames = null }, progress, ct), $"Base de datos {databaseName}", request.Destination, ct);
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
            var delivered = new List<string>();
            var failures = new List<string>();
            var primary = await RunIsolatedAsync(() => CreateAsync(primaryRequest, progress, ct), "Destino principal", request.Destination, ct);
            var targets = additionalDestinations.ToList();
            var recoveredToStaging = false;
            if (string.IsNullOrWhiteSpace(primary.OutputPath) && request.DestinationProvider == BackupDestinationProvider.Local && request.DatabaseEngine != DatabaseEngine.SqlServer)
            {
                // If the selected local destination cannot be written, still create
                // one staged archive so the other configured destinations can be tried.
                var fallbackDirectory = Path.Combine(AppDataPaths.RootDirectory, "DeliveryStaging");
                var fallbackRequest = primaryRequest with { Destination = fallbackDirectory };
                var fallback = await RunIsolatedAsync(() => CreateAsync(fallbackRequest, progress, ct), "Área temporal de recuperación", fallbackDirectory, ct);
                if (!string.IsNullOrWhiteSpace(fallback.OutputPath))
                {
                    failures.Add($"Destino principal: {primary.Message}");
                    primary = fallback;
                    recoveredToStaging = true;
                    targets.Insert(0, new BackupDestinationTarget(BackupDestinationProvider.Local, request.Destination));
                    ActivityLog.Add($"Falló el destino local principal «{request.Destination}». Se creó una copia temporal para intentar los demás destinos: {fallback.OutputPath}", "Error", "Copia en destino principal", fallback.OutputPath);
                }
                else if (!fallback.Success)
                {
                    failures.Add($"Destino principal: {primary.Message}");
                    failures.Add($"Área temporal: {fallback.Message}");
                }
            }
            if (!primary.Success && failures.Count == 0) failures.Add($"Destino principal: {primary.Message}");
            if (string.IsNullOrWhiteSpace(primary.OutputPath))
            {
                var noArchiveMessage = failures.Count == 0 ? primary.Message : string.Join(" ", failures);
                return primary with { Message = noArchiveMessage };
            }

            foreach (var target in targets
                .Where(target => recoveredToStaging || target.Provider != request.DestinationProvider || target.Provider == BackupDestinationProvider.Local && !SamePath(target.Destination, request.Destination))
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
                        localFolder = ResolveTaskFolder(localFolder, request.TaskFolderName);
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
                        await CloudStorageService.UploadAsync(extraCloudProvider, primary.OutputPath, ct, request.TaskFolderName);
                        var cloudPath = CloudStorageService.GetDestinationPath(extraCloudProvider, request.TaskFolderName);
                        try { if (primary.FileIssues.Count == 0) await CloudStorageService.SyncRetentionAsync(extraCloudProvider, request.Name, Path.GetDirectoryName(primary.OutputPath)!, ct, request.TaskFolderName); }
                        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException)
                        {
                            ActivityLog.Add($"El archivo se envió a {label}, pero no se pudo sincronizar la retención remota: {ex.Message}", "Error", "Retención en nube", primary.OutputPath);
                        }
                        delivered.Add($"{label} ({cloudPath})");
                        ActivityLog.Add($"La copia «{request.Name}» también se subió a {label} en «{cloudPath}».", "Información", "Copia en destino adicional", primary.OutputPath);
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    failures.Add($"{label}: {ex.Message}");
                    ActivityLog.Add($"No se pudo copiar «{request.Name}» al destino adicional {label}: {ex.Message}", "Error", "Copia en destino adicional", primary.OutputPath);
                }
            }

            var message = failures.Count == 0
                ? $"Copia creada correctamente. Destino principal: {DescribePrimary(request)}. Copias adicionales: {string.Join(", ", delivered)}."
                : $"La copia terminó con incidencias. Copias completadas: {string.Join(", ", delivered)}. Errores: {string.Join("; ", failures)}";
            return new(failures.Count == 0, message + BackupFileErrors.Describe(primary.FileIssues), primary.OutputPath, primary.FileCount) { FileIssues = primary.FileIssues };
        }

        if (request.DestinationProvider == BackupDestinationProvider.Local)
        {
            try
            {
                var resolved = LocalDestinationBinding.Resolve(request.Destination);
                resolved = ResolveTaskFolder(resolved, request.TaskFolderName);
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
            return new(false, "Para subir una copia SQL Server a la nube, configura primero una carpeta temporal local o UNC en Ajustes. El servicio SQL Server necesita permiso de escritura y la cuenta que ejecuta YBackup necesita acceso para empaquetar el archivo.");
        if (request.DatabaseEngine == DatabaseEngine.SqlServer)
        {
            var useUnc = Preferences.Get("Database.SqlServerStagingMode", stage.StartsWith("\\\\", StringComparison.Ordinal) ? "UNC" : "Local") == "UNC";
            if (!useUnc && !IsLocalSqlServer(request.ConnectionString))
                return new(false, "La ruta temporal local solo sirve si SQL Server está en este equipo. Este servidor parece remoto; cambia el tipo de ruta a UNC en Ajustes.");
            if (useUnc != stage.StartsWith("\\\\", StringComparison.Ordinal))
                return new(false, "El tipo de ruta temporal de SQL Server no coincide con la ruta guardada. Revísalo en Ajustes.");
            if (!DestinationAvailability.Check(stage).Accessible)
                return new(false, $"La carpeta temporal no está accesible desde este equipo: {stage}. Comprueba que exista y que la cuenta de Windows que ejecuta YBackup tenga acceso.");
        }
        else Directory.CreateDirectory(stage);
        var localRequest = request with { Destination = stage, DestinationProvider = BackupDestinationProvider.Local };
        progress?.Invoke($"Preparando copia local antes de subirla a {CloudStorageService.ProviderName(provider)}…");
        var result = await CreateLocalAsync(localRequest, progress, ct);
        if (!result.Success || string.IsNullOrWhiteSpace(result.OutputPath)) return result;
        try
        {
            progress?.Invoke($"Subiendo {Path.GetFileName(result.OutputPath)} a {CloudStorageService.ProviderName(provider)}…");
            await CloudStorageService.UploadAsync(provider, result.OutputPath, ct, request.TaskFolderName);
            var cloudPath = CloudStorageService.GetDestinationPath(provider, request.TaskFolderName);
            ActivityLog.Add($"Copia «{request.Name}» subida correctamente a {CloudStorageService.ProviderName(provider)} en «{cloudPath}». Archivo: {Path.GetFileName(result.OutputPath)}.", "Información", "Copia en nube", result.OutputPath);
            try { if (result.FileIssues.Count == 0) await CloudStorageService.SyncRetentionAsync(provider, request.Name, stage, ct, request.TaskFolderName); }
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
            return new(false, $"No se pudo subir la copia a {CloudStorageService.ProviderName(provider)}. Consulta el registro de actividad para ver el error." + (request.Kind != BackupKind.Full ? " La próxima copia incremental o diferencial deberá iniciarse con una copia completa." : ""), result.OutputPath, result.FileCount) { FileIssues = result.FileIssues };
        }
    }

    private static async Task<OperationResult> RunIsolatedAsync(Func<Task<OperationResult>> operation, string itemName, string? path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try { return await operation(); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            var message = $"Falló «{itemName}»: {ex.Message}";
            ActivityLog.Add(message, "Error", "Copia", path);
            return new(false, message);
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

    private static bool IsLocalSqlServer(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) return false;
        try
        {
            var dataSource = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString).DataSource.Trim();
            if (dataSource.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase)) dataSource = dataSource[4..];
            if (dataSource.StartsWith("np:", StringComparison.OrdinalIgnoreCase)) dataSource = dataSource[3..];
            var host = dataSource.Split(',', '\\')[0].Trim().Trim('[', ']');
            if (host is "." or "(local)" or "(localdb)" || host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                host.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)) return true;
            return System.Net.IPAddress.TryParse(host, out var address) && System.Net.IPAddress.IsLoopback(address);
        }
        catch (ArgumentException) { return false; }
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

    private static string ResolveTaskFolder(string destination, string? taskFolderName) =>
        string.IsNullOrWhiteSpace(taskFolderName) ? destination : Path.Combine(destination, BackupService.SafeTaskFolderName(taskFolderName));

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
