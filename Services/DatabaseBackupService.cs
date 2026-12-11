using System.Diagnostics;
using Microsoft.Data.SqlClient;
using MySqlConnector;

namespace YBackup.Services;

public static class DatabaseBackupService
{
    public static async Task<IReadOnlyList<string>> ListDatabasesAsync(DatabaseEngine engine, string connectionString, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) throw new ArgumentException("Indica una cadena de conexión.", nameof(connectionString));
        if (engine == DatabaseEngine.SqlServer)
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(ct);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT name FROM sys.databases WHERE database_id > 4 AND state_desc = 'ONLINE' ORDER BY name";
            await using var reader = await command.ExecuteReaderAsync(ct);
            var databases = new List<string>();
            while (await reader.ReadAsync(ct)) databases.Add(reader.GetString(0));
            return databases;
        }
        if (engine == DatabaseEngine.MySql)
        {
            await using var connection = new MySqlConnection(connectionString);
            await connection.OpenAsync(ct);
            await using var command = connection.CreateCommand();
            command.CommandText = "SHOW DATABASES";
            await using var reader = await command.ExecuteReaderAsync(ct);
            var systemDatabases = new HashSet<string>(new[] { "information_schema", "mysql", "performance_schema", "sys" }, StringComparer.OrdinalIgnoreCase);
            var databases = new List<string>();
            while (await reader.ReadAsync(ct)) { var name = reader.GetString(0); if (!systemDatabases.Contains(name)) databases.Add(name); }
            return databases;
        }
        throw new InvalidOperationException("Selecciona SQL Server o MySQL/MariaDB para cargar las bases de datos.");
    }

    public static async Task<OperationResult> CreateAsync(BackupRequest request, Action<string>? progress, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.ConnectionString) || string.IsNullOrWhiteSpace(request.DatabaseName)) return new(false, "Indica la conexión y la base de datos que quieres respaldar.");
        if (request.DatabaseEngine == DatabaseEngine.SqlServer)
            return await CreateSqlServerAsync(request, progress, ct);
        var tool = FindMySqlDumpTool();
        if (tool is null) return new(false, "No se encontró el cliente de copia MySQL/MariaDB. Configura una ruta válida en Ajustes → MySQL / MariaDB o mediante la variable de entorno MYSQLDUMP_PATH.");

        const string extension = ".sql";
        var temp = Path.Combine(Path.GetTempPath(), $"YBackup-{Guid.NewGuid():N}{extension}");
        var metadata = Path.Combine(Path.GetTempPath(), $"YBackup-{Guid.NewGuid():N}.json");
        try
        {
            progress?.Invoke($"Exportando base de datos {request.DatabaseName} con {Path.GetFileName(tool)}…");
            var arguments = BuildMySqlDumpArguments(request.ConnectionString, request.DatabaseName, temp);
            var environment = BuildMySqlEnvironment(request.ConnectionString);
            var result = await RunToolAsync(tool, arguments, environment, ct);
            var retriedWithLegacyCharset = false;
            if (result.ExitCode != 0 && result.Output.Contains("it has no fields", StringComparison.OrdinalIgnoreCase))
            {
                var firstAttemptOutput = result.Output;
                try { File.Delete(temp); } catch (IOException) { }
                progress?.Invoke("Reintentando la exportación con el juego de caracteres utf8 para compatibilidad con MySQL antiguo…");
                var compatibleArguments = BuildMySqlDumpArguments(request.ConnectionString, request.DatabaseName, temp, "utf8");
                result = await RunToolAsync(tool, compatibleArguments, environment, ct);
                retriedWithLegacyCharset = true;
                if (result.ExitCode != 0)
                    result = (result.ExitCode, $"Primer intento:\n{firstAttemptOutput}\nReintento con --default-character-set=utf8:\n{result.Output}");
                else
                    ActivityLog.Add($"La exportación MySQL/MariaDB de «{request.DatabaseName}» se completó al reintentar con el juego de caracteres utf8 para compatibilidad con el servidor antiguo.", "Información", "Copia MySQL/MariaDB", request.Destination);
            }
            if (result.ExitCode != 0 || !File.Exists(temp) || new FileInfo(temp).Length == 0)
            {
                var permissionHint = GetMySqlDumpPermissionHint(result.Output);
                var crashHint = GetMySqlDumpCrashHint(result.ExitCode, result.Output, tool);
                var charsetHint = retriedWithLegacyCharset ? "\nYBackup reintentó con --default-character-set=utf8 por el mensaje «it has no fields», pero la exportación sigue fallando. Comprueba el juego de caracteres y la estructura de la tabla en MySQL." : string.Empty;
                var message = $"La herramienta de volcado MySQL/MariaDB terminó con código {FormatExitCode(result.ExitCode)} o no creó un respaldo.{charsetHint}{crashHint}{permissionHint}\n{result.Output}";
                ActivityLog.Add(message, "Error", "Copia MySQL/MariaDB", request.Destination);
                return new(false, message);
            }
            var name = $"{request.Name}-{request.DatabaseName}";
            await File.WriteAllTextAsync(metadata, System.Text.Json.JsonSerializer.Serialize(new DatabaseArchiveMetadata(request.DatabaseEngine, request.DatabaseName, extension)), ct);
            return await BackupService.CreateAsync(request with { Sources = new[] { temp, metadata }, DatabaseEngine = DatabaseEngine.None, Name = name, SourceLocation = null }, progress, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or SqlException or MySqlException)
        {
            ActivityLog.Add($"Error al respaldar base de datos: {ex.Message}", "Error", "Base de datos");
            return new(false, $"No se pudo exportar la base de datos.\n{ex.Message}");
        }
        finally { try { File.Delete(temp); File.Delete(metadata); } catch (IOException) { } }
    }

    public static async Task<OperationResult> CreateManyAsync(BackupRequest request, Action<string>? progress, CancellationToken ct)
    {
        var databases = request.DatabaseNames?.Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? [];
        if (databases.Length == 0) return new(false, "Selecciona al menos una base de datos.");

        var completed = new List<string>();
        var failures = new List<string>();
        foreach (var database in databases)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Invoke($"Respaldando base de datos {database} ({completed.Count + failures.Count + 1} de {databases.Length})…");
            OperationResult result;
            try { result = await CreateAsync(request with { DatabaseName = database, DatabaseNames = null }, progress, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                result = new(false, $"Falló la copia de «{database}»: {ex.Message}");
                ActivityLog.Add(result.Message, "Error", "Copia de base de datos", request.Destination);
            }
            if (result.Success) completed.Add(database);
            else failures.Add($"{database}: {result.Message}");
        }

        if (failures.Count == 0)
            return new(true, $"Se crearon correctamente {completed.Count} copias de bases de datos: {string.Join(", ", completed)}.");

        var summary = completed.Count == 0
            ? "No se pudo crear ninguna copia de base de datos."
            : $"Se crearon {completed.Count} de {databases.Length} copias. Las bases completadas fueron: {string.Join(", ", completed)}.";
        return new(false, $"{summary}\n\n{string.Join("\n\n", failures)}");
    }

    public static async Task<OperationResult> RestoreAsync(DatabaseEngine engine, string connectionString, string database, string dumpPath, CancellationToken ct = default)
    {
        if (engine == DatabaseEngine.SqlServer) return await RestoreSqlServerAsync(connectionString, database, dumpPath, Path.GetDirectoryName(Path.GetFullPath(dumpPath))!, ct);
        if (string.IsNullOrWhiteSpace(database) || database.Length > 64 || database.Contains('\0')) return new(false, "El nombre de la base MySQL/MariaDB debe tener entre 1 y 64 caracteres y no contener caracteres nulos.");
        var tool = FindTool(["mariadb.exe", "mysql.exe"], "MYSQL_PATH");
        if (tool is null) return new(false, "No se encontró el cliente de restauración MySQL/MariaDB incluido ni una herramienta instalada. Configura MYSQL_PATH para indicar otra ruta.");
        try
        {
            var builder = new MySqlConnectionStringBuilder(connectionString) { Database = "" };
            await using (var connection = new MySqlConnection(builder.ConnectionString))
            {
                await connection.OpenAsync(ct);
                await using var createDatabase = connection.CreateCommand();
                createDatabase.CommandText = $"CREATE DATABASE IF NOT EXISTS {QuoteMySqlIdentifier(database)}";
                await createDatabase.ExecuteNonQueryAsync(ct);
            }
            var mysqlArgs = BuildMySqlRestoreArguments(connectionString, database);
            var mysqlResult = await RunToolWithInputAsync(tool, mysqlArgs, dumpPath, BuildMySqlEnvironment(connectionString), ct);
            var result = mysqlResult.ExitCode == 0 ? new OperationResult(true, "Base de datos MySQL/MariaDB restaurada correctamente.") : new OperationResult(false, $"La herramienta de restauración MySQL/MariaDB terminó con código {mysqlResult.ExitCode}.\n{mysqlResult.Output}");
            ActivityLog.Add(result.Message, result.Success ? "Información" : "Error", "Restauración MySQL/MariaDB", dumpPath);
            return result;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or MySqlException)
        {
            ActivityLog.Add($"Error al restaurar MySQL/MariaDB: {ex.Message}", "Error", "Restauración MySQL/MariaDB", dumpPath);
            return new(false, ex.Message);
        }
    }

    public static async Task<OperationResult> RestoreAsync(DatabaseEngine engine, string connectionString, string database, string dumpPath, string serverAccessibleDirectory, CancellationToken ct)
    {
        if (engine == DatabaseEngine.SqlServer) return await RestoreSqlServerAsync(connectionString, database, dumpPath, serverAccessibleDirectory, ct);
        return await RestoreAsync(engine, connectionString, database, dumpPath, ct);
    }

    private static async Task<OperationResult> CreateSqlServerAsync(BackupRequest request, Action<string>? progress, CancellationToken ct)
    {
        string? backupPath = null;
        var metadataPath = Path.Combine(Path.GetTempPath(), $"YBackup-{Guid.NewGuid():N}.json");
        try
        {
            var destination = Path.GetFullPath(request.Destination);
            var builder = new SqlConnectionStringBuilder(request.ConnectionString) { InitialCatalog = "master" };
            if (IsRemoteSqlServer(builder.DataSource) && !IsUncPath(destination))
                return new(false, "El servidor SQL es remoto. El destino debe ser una carpeta compartida UNC (\\\\servidor\\recurso) accesible desde este equipo y con permisos de escritura para la cuenta del servicio SQL Server.");

            Directory.CreateDirectory(destination);
            backupPath = Path.Combine(destination, $".ybackup-{Guid.NewGuid():N}.bak");
            progress?.Invoke($"Creando copia SQL Server de {request.DatabaseName}…");
            await using (var connection = new SqlConnection(builder.ConnectionString))
            {
                await connection.OpenAsync(ct);
                await using var command = connection.CreateCommand();
                command.CommandTimeout = 0;
                command.CommandText = $"BACKUP DATABASE {QuoteSqlIdentifier(request.DatabaseName!)} TO DISK = @backupPath WITH COPY_ONLY, CHECKSUM, INIT;";
                command.Parameters.Add(new SqlParameter("@backupPath", System.Data.SqlDbType.NVarChar, 4000) { Value = backupPath });
                await command.ExecuteNonQueryAsync(ct);
            }
            if (!File.Exists(backupPath) || new FileInfo(backupPath).Length == 0) return new(false, "SQL Server no creó un archivo de copia .bak.");
            await File.WriteAllTextAsync(metadataPath, System.Text.Json.JsonSerializer.Serialize(new DatabaseArchiveMetadata(DatabaseEngine.SqlServer, request.DatabaseName!, ".bak")), ct);
            var result = await BackupService.CreateAsync(request with { Sources = new[] { backupPath, metadataPath }, DatabaseEngine = DatabaseEngine.None, Name = $"{request.Name}-{request.DatabaseName}", SourceLocation = null }, progress, ct);
            return result.Success ? result : result with { Message = result.Message + "\nEl archivo temporal .bak se eliminará al terminar." };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or SqlException)
        {
            var message = GetSqlServerBackupFailure(ex, request.Destination);
            ActivityLog.Add(message, "Error", "Copia SQL Server", request.Destination);
            return new(false, message);
        }
        finally
        {
            try { if (backupPath is not null) File.Delete(backupPath); File.Delete(metadataPath); } catch (IOException) { }
        }
    }

    private static async Task<OperationResult> RestoreSqlServerAsync(string connectionString, string database, string backupPath, string serverAccessibleDirectory, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(database) || database.Length > 128) return new(false, "El nombre de la base SQL Server debe tener entre 1 y 128 caracteres.");
        string? stagedBackup = null;
        var existingDatabase = false;
        try
        {
            var builder = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" };
            var sharedDirectory = Path.GetFullPath(serverAccessibleDirectory);
            if (IsRemoteSqlServer(builder.DataSource) && !IsUncPath(sharedDirectory))
                return new(false, "El servidor SQL es remoto y no puede leer una ruta local de este equipo. Selecciona la copia desde una carpeta UNC compartida a la que tenga acceso la cuenta del servicio SQL Server.");
            if (!Directory.Exists(sharedDirectory)) return new(false, $"No existe la carpeta accesible por SQL Server: {sharedDirectory}");

            stagedBackup = Path.Combine(sharedDirectory, $".ybackup-restore-{Guid.NewGuid():N}.bak");
            var targetPrefix = SafeFilePart(database);
            File.Copy(backupPath, stagedBackup, overwrite: false);
            await using var connection = new SqlConnection(builder.ConnectionString);
            await connection.OpenAsync(ct);
            await using (var existsCommand = connection.CreateCommand())
            {
                existsCommand.CommandText = "SELECT CASE WHEN DB_ID(@databaseName) IS NULL THEN 0 ELSE 1 END";
                existsCommand.Parameters.Add(new SqlParameter("@databaseName", System.Data.SqlDbType.NVarChar, 128) { Value = database });
                existingDatabase = Convert.ToInt32(await existsCommand.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture) == 1;
            }

            var files = new List<(string LogicalName, string Type, long FileId)>();
            await using (var listCommand = connection.CreateCommand())
            {
                listCommand.CommandTimeout = 0;
                listCommand.CommandText = "RESTORE FILELISTONLY FROM DISK = @backupPath;";
                listCommand.Parameters.Add(new SqlParameter("@backupPath", System.Data.SqlDbType.NVarChar, 4000) { Value = stagedBackup });
                await using var reader = await listCommand.ExecuteReaderAsync(ct);
                var logicalOrdinal = reader.GetOrdinal("LogicalName"); var typeOrdinal = reader.GetOrdinal("Type"); var idOrdinal = reader.GetOrdinal("FileID"); var presentOrdinal = reader.GetOrdinal("IsPresent");
                while (await reader.ReadAsync(ct))
                {
                    if (!reader.GetBoolean(presentOrdinal)) continue;
                    var type = reader.GetString(typeOrdinal);
                    if (type is not ("D" or "L")) return new(false, $"La copia incluye un tipo de archivo SQL Server ({type}) que requiere una ruta de restauración especializada.");
                    files.Add((reader.GetString(logicalOrdinal), type, Convert.ToInt64(reader.GetValue(idOrdinal), System.Globalization.CultureInfo.InvariantCulture)));
                }
            }
            if (files.Count == 0) return new(false, "El archivo .bak no contiene archivos de base de datos restaurables.");

            var dataDirectory = sharedDirectory;
            var logDirectory = sharedDirectory;
            await using (var pathsCommand = connection.CreateCommand())
            {
                pathsCommand.CommandText = "SELECT CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(4000)), CAST(SERVERPROPERTY('InstanceDefaultLogPath') AS nvarchar(4000))";
                await using var pathsReader = await pathsCommand.ExecuteReaderAsync(ct);
                if (await pathsReader.ReadAsync(ct))
                {
                    var dataPath = pathsReader.IsDBNull(0) ? null : pathsReader.GetString(0);
                    var logPath = pathsReader.IsDBNull(1) ? null : pathsReader.GetString(1);
                    if (!string.IsNullOrWhiteSpace(dataPath)) dataDirectory = dataPath;
                    if (!string.IsNullOrWhiteSpace(logPath)) logDirectory = logPath;
                }
            }
            if (dataDirectory == sharedDirectory || logDirectory == sharedDirectory)
            {
                await using var masterPathCommand = connection.CreateCommand();
                masterPathCommand.CommandText = "SELECT physical_name FROM sys.master_files WHERE database_id = DB_ID(N'master') AND file_id = 1";
                var masterPath = await masterPathCommand.ExecuteScalarAsync(ct) as string;
                var masterDirectory = string.IsNullOrWhiteSpace(masterPath) ? null : Path.GetDirectoryName(masterPath);
                if (!string.IsNullOrWhiteSpace(masterDirectory))
                {
                    if (dataDirectory == sharedDirectory) dataDirectory = masterDirectory;
                    if (logDirectory == sharedDirectory) logDirectory = masterDirectory;
                }
            }

            if (existingDatabase)
            {
                await using var singleUser = connection.CreateCommand();
                singleUser.CommandText = $"ALTER DATABASE {QuoteSqlIdentifier(database)} SET SINGLE_USER WITH ROLLBACK IMMEDIATE;";
                await singleUser.ExecuteNonQueryAsync(ct);
            }

            var moveClauses = new List<string>();
            foreach (var file in files)
            {
                var extension = file.Type == "L" ? ".ldf" : file.FileId == 1 ? ".mdf" : ".ndf";
                var physicalPath = Path.Combine(file.Type == "L" ? logDirectory : dataDirectory, $"{targetPrefix}_{file.FileId}{extension}");
                moveClauses.Add($"MOVE {QuoteSqlLiteral(file.LogicalName)} TO {QuoteSqlLiteral(physicalPath)}");
            }
            try
            {
                await using var restoreCommand = connection.CreateCommand();
                restoreCommand.CommandTimeout = 0;
                restoreCommand.CommandText = $"RESTORE DATABASE {QuoteSqlIdentifier(database)} FROM DISK = @backupPath WITH FILE = 1, {string.Join(", ", moveClauses)}, REPLACE, RECOVERY;";
                restoreCommand.Parameters.Add(new SqlParameter("@backupPath", System.Data.SqlDbType.NVarChar, 4000) { Value = stagedBackup });
                await restoreCommand.ExecuteNonQueryAsync(ct);
            }
            finally
            {
                if (existingDatabase)
                {
                    try
                    {
                        await using var multiUser = connection.CreateCommand();
                        multiUser.CommandText = $"IF DB_ID({QuoteSqlLiteral(database)}) IS NOT NULL ALTER DATABASE {QuoteSqlIdentifier(database)} SET MULTI_USER;";
                        await multiUser.ExecuteNonQueryAsync(CancellationToken.None);
                    }
                    catch (SqlException) { }
                }
            }
            return new(true, $"Base SQL Server «{database}» restaurada correctamente.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or SqlException)
        {
            ActivityLog.Add($"Error al restaurar SQL Server: {ex.Message}", "Error", "Restauración", backupPath);
            return new(false, $"No se pudo restaurar SQL Server. Comprueba permisos RESTORE DATABASE y el acceso de la cuenta del servicio SQL Server a la carpeta compartida.\n{ex.Message}");
        }
        finally { try { if (stagedBackup is not null) File.Delete(stagedBackup); } catch (IOException) { } }
    }

    private static string QuoteSqlIdentifier(string value) => "[" + value.Replace("]", "]]", StringComparison.Ordinal) + "]";
    private static string QuoteSqlLiteral(string value) => "N'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
    private static string QuoteMySqlIdentifier(string value) => "`" + value.Replace("`", "``", StringComparison.Ordinal) + "`";
    private static string SafeFilePart(string value) => string.Concat(value.Select(character => Path.GetInvalidFileNameChars().Contains(character) ? '_' : character));
    private static bool IsUncPath(string path) => path.StartsWith("\\\\", StringComparison.Ordinal);

    private static bool IsRemoteSqlServer(string dataSource)
    {
        var source = dataSource.Trim();
        if (source.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase)) source = source[4..];
        if (source.StartsWith("(localdb)", StringComparison.OrdinalIgnoreCase)) return false;
        var host = source.Split(',', '\\')[0].Trim();
        return host.Length > 0 && host is not ("." or "(local)" or "localhost" or "127.0.0.1" or "::1") && !host.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);
    }

    private static string[] BuildMySqlDumpArguments(string cs, string db, string output, string? defaultCharacterSet = null)
    {
        var b = new MySqlConnectionStringBuilder(cs);
        var arguments = new List<string> { "--host", b.Server, "--port", b.Port.ToString(), "--user", b.UserID, "--verbose", "--no-create-db", "--no-tablespaces", "--skip-add-locks", "--routines", "--events", "--triggers", "--single-transaction", "--result-file", output };
        if (!string.IsNullOrWhiteSpace(defaultCharacterSet)) arguments.Add($"--default-character-set={defaultCharacterSet}");
        arguments.Add(db);
        return arguments.ToArray();
    }

    private static string GetMySqlDumpPermissionHint(string output)
    {
        if (output.Contains("SHOW EVENTS", StringComparison.OrdinalIgnoreCase) || output.Contains("EVENT command denied", StringComparison.OrdinalIgnoreCase))
            return "\nYBackup incluye los eventos MySQL en la copia. Concede el privilegio EVENT sobre la base de datos a esta cuenta y vuelve a intentarlo.";
        if (output.Contains("SHOW VIEW", StringComparison.OrdinalIgnoreCase) || output.Contains("PROCESS command denied", StringComparison.OrdinalIgnoreCase))
            return "\nComprueba que el usuario tenga los permisos SHOW VIEW y SELECT necesarios sobre la base de datos y los objetos que se van a exportar.";
        if (output.Contains("Access denied", StringComparison.OrdinalIgnoreCase) || output.Contains("command denied", StringComparison.OrdinalIgnoreCase))
            return "\nLa cuenta MySQL no tiene algún permiso requerido para exportar esta base. Comprueba los privilegios de lectura y exportación con el administrador de MySQL.";
        return string.Empty;
    }

    private static string GetMySqlDumpCrashHint(int exitCode, string output, string tool)
    {
        // Windows reports native process exceptions as signed NTSTATUS values.
        if (unchecked((uint)exitCode) != 0xC0000005 &&
            !output.Contains("0xC0000005", StringComparison.OrdinalIgnoreCase) &&
            !output.Contains("access violation", StringComparison.OrdinalIgnoreCase) &&
            !output.Contains("infracción de acceso", StringComparison.OrdinalIgnoreCase))
            return string.Empty;

        return $"\n\nAVISO: {Path.GetFileName(tool)} se cerró por una infracción de acceso (0xC0000005). Windows terminó el cliente de exportación; no es un error de contraseña ni de permisos de MySQL. YBackup descarta el volcado incompleto.\n" +
               "Posibles causas: incompatibilidad entre la versión del cliente y el servidor MySQL/MariaDB; un objeto concreto (vista, rutina, evento o trigger) que activa un fallo del cliente; bibliotecas de ejecución o archivos del cliente dañados; o un defecto de esa versión de mysqldump.\n" +
               "Qué probar: instalar una versión actualizada o compatible de MySQL Client o MariaDB Client y seleccionar su mysqldump.exe o mariadb-dump.exe en Ajustes → MySQL / MariaDB. También puedes indicar la ruta mediante la variable de entorno MYSQLDUMP_PATH. Si solo falla esta base, probar a exportarla por partes ayuda a identificar el objeto que provoca el cierre. El archivo .pdb ausente solo impide depurar la línea exacta y no causa el cierre.";
    }

    private static string FormatExitCode(int exitCode) =>
        $"{exitCode} (0x{unchecked((uint)exitCode):X8})";

    private static string GetSqlServerBackupFailure(Exception exception, string destination)
    {
        var detail = exception.Message;
        var allDetails = exception.ToString();
        var accessDenied = allDetails.Contains("Operating system error 5", StringComparison.OrdinalIgnoreCase)
            || allDetails.Contains("error de sistema operativo 5", StringComparison.OrdinalIgnoreCase)
            || allDetails.Contains("Access is denied", StringComparison.OrdinalIgnoreCase)
            || allDetails.Contains("Acceso denegado", StringComparison.OrdinalIgnoreCase);

        var hint = IsUncPath(destination)
            ? accessDenied
                ? "SQL Server recibió acceso denegado al crear el .bak en esta ruta UNC. La identidad del servicio SQL Server necesita permiso de escritura tanto en el recurso compartido SMB como en sus permisos NTFS. Comprueba esa identidad en SQL Server Configuration Manager; el permiso SQL BACKUP DATABASE no concede acceso al recurso compartido."
                : "Comprueba por separado el permiso SQL BACKUP DATABASE y que la identidad del servicio SQL Server pueda crear archivos en el recurso compartido SMB y en sus permisos NTFS."
            : accessDenied
                ? "Windows denegó al servicio SQL Server la creación del .bak en esta carpeta. Concede escritura NTFS a la identidad del servicio SQL Server; el permiso SQL BACKUP DATABASE no concede acceso al sistema de archivos."
                : "Comprueba el permiso SQL BACKUP DATABASE y que la identidad del servicio SQL Server tenga escritura NTFS en la carpeta de destino.";

        return $"No se pudo crear la copia SQL Server. {hint}\nRuta del .bak: {destination}\nDetalle del motor: {detail}";
    }

    private static string[] BuildMySqlRestoreArguments(string cs, string db)
    {
        var b = new MySqlConnectionStringBuilder(cs);
        return ["--host", b.Server, "--port", b.Port.ToString(), "--user", b.UserID, "--database", db];
    }

    private static Dictionary<string, string?> BuildMySqlEnvironment(string cs)
    {
        var b = new MySqlConnectionStringBuilder(cs);
        return new() { ["MYSQL_PWD"] = b.Password };
    }

    private static string? FindMySqlDumpTool()
    {
        var configuredPath = Preferences.Get("Database.MySqlDumpPath", "").Trim().Trim('"');
        if (!string.IsNullOrWhiteSpace(configuredPath) && File.Exists(configuredPath)) return configuredPath;

        var environmentPath = Environment.GetEnvironmentVariable("MYSQLDUMP_PATH")?.Trim().Trim('"');
        if (!string.IsNullOrWhiteSpace(environmentPath) && File.Exists(environmentPath)) return environmentPath;

        var bundledDirectory = Path.Combine(AppContext.BaseDirectory, "Tools", "MySQL", "win-x64");
        foreach (var executable in new[] { "mariadb-dump.exe", "mysqldump.exe" })
        {
            var candidate = Path.Combine(bundledDirectory, executable);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static string? FindTool(IReadOnlyList<string> executables, string pathVariable)
    {
        var explicitPath = Environment.GetEnvironmentVariable(pathVariable);
        if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath)) return explicitPath;
        var bundledDirectory = Path.Combine(AppContext.BaseDirectory, "Tools", "MySQL", "win-x64");
        foreach (var executable in executables)
        {
            var bundledCandidate = Path.Combine(bundledDirectory, executable);
            if (File.Exists(bundledCandidate)) return bundledCandidate;
        }
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var executable in executables)
            {
                var candidate = Path.Combine(directory.Trim('"'), executable);
                if (File.Exists(candidate)) return candidate;
            }
        }
        return null;
    }

    private static async Task<(int ExitCode, string Output)> RunToolAsync(string executable, IReadOnlyList<string> arguments, Dictionary<string, string?>? environment, CancellationToken ct)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        if (environment is not null) foreach (var pair in environment) start.Environment[pair.Key] = pair.Value;
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"No se pudo iniciar {Path.GetFileName(executable)}.");
        using var killOnCancellation = ProcessCancellation.KillOnCancellation(process, ct);
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await ProcessCancellation.WaitForExitAsync(process, ct);
        return (process.ExitCode, (await stdout) + Environment.NewLine + (await stderr));
    }

    private static async Task<(int ExitCode, string Output)> RunToolWithInputAsync(string executable, IReadOnlyList<string> arguments, string inputPath, Dictionary<string, string?>? environment, CancellationToken ct)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, CreateNoWindow = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        if (environment is not null) foreach (var pair in environment) start.Environment[pair.Key] = pair.Value;
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"No se pudo iniciar {Path.GetFileName(executable)}.");
        using var killOnCancellation = ProcessCancellation.KillOnCancellation(process, ct);
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            await using (var input = new FileStream(inputPath, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, useAsync: true))
                await input.CopyToAsync(process.StandardInput.BaseStream, 131072, ct);
            process.StandardInput.Close();
            await ProcessCancellation.WaitForExitAsync(process, ct);
        }
        catch
        {
            await ProcessCancellation.KillAndWaitAsync(process);
            throw;
        }
        return (process.ExitCode, (await stdout) + Environment.NewLine + (await stderr));
    }

}

public sealed record DatabaseArchiveMetadata(DatabaseEngine Engine, string DatabaseName, string Extension);
