using System.Diagnostics;
using System.Text;
using MySqlConnector;
using Microsoft.Data.SqlClient;

namespace YBackup.Services;

public static class DatabaseBackupService
{
    public static async Task<OperationResult> CreateAsync(BackupRequest request, Action<string>? progress, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.ConnectionString) || string.IsNullOrWhiteSpace(request.DatabaseName))
            return new(false, "Indica la conexión y la base de datos que quieres respaldar.");
        var temp = Path.Combine(Path.GetTempPath(), $"YBackup-{Guid.NewGuid():N}.sql");
        try
        {
            if (request.DatabaseEngine == DatabaseEngine.SqlServer)
                await ExportSqlServerAsync(request.ConnectionString, request.DatabaseName, temp, progress, ct);
            else if (request.DatabaseEngine == DatabaseEngine.MySql)
                await ExportMySqlAsync(request.ConnectionString, request.DatabaseName, temp, progress, ct);
            else return new(false, "Motor de base de datos no reconocido.");
            return await BackupService.CreateAsync(request with { Sources = new[] { temp }, DatabaseEngine = DatabaseEngine.None, Name = $"{request.Name}-{request.DatabaseName}" }, progress, ct);
        }
        catch (Exception ex) when (ex is SqlException or MySqlException or IOException or InvalidOperationException)
        {
            ActivityLog.Add($"Error al respaldar base de datos: {ex.Message}", "Error", "Base de datos");
            return new(false, $"No se pudo exportar la base de datos.\n{ex.Message}");
        }
        finally { try { File.Delete(temp); } catch (IOException) { } }
    }

    private static async Task ExportSqlServerAsync(string cs, string db, string output, Action<string>? progress, CancellationToken ct)
    {
        await using var connection = new SqlConnection(cs);
        await connection.OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT TABLE_SCHEMA, TABLE_NAME FROM [{db.Replace("]", "]]")}.INFORMATION_SCHEMA.TABLES WHERE TABLE_TYPE='BASE TABLE' ORDER BY TABLE_SCHEMA,TABLE_NAME";
        var tables = new List<(string Schema, string Table)>();
        await using (var reader = await command.ExecuteReaderAsync(ct)) while (await reader.ReadAsync(ct)) tables.Add((reader.GetString(0), reader.GetString(1)));
        await using var writer = new StreamWriter(output, false, new UTF8Encoding(false));
        await writer.WriteLineAsync($"-- YBackup SQL Server export: {db}");
        foreach (var (schema, table) in tables)
        {
            ct.ThrowIfCancellationRequested(); progress?.Invoke($"Exportando {schema}.{table}…");
            command.CommandText = $"SELECT * FROM [{schema.Replace("]", "]]")}].[{table.Replace("]", "]]")}]";
            await using var rows = await command.ExecuteReaderAsync(ct);
            var columns = Enumerable.Range(0, rows.FieldCount).Select(rows.GetName).ToArray();
            while (await rows.ReadAsync(ct))
            {
                var values = Enumerable.Range(0, rows.FieldCount).Select(i => SqlLiteral(rows.GetValue(i)));
                var escaped = columns.Select(c => $"[{c.Replace("]", "]]")}]");
                await writer.WriteLineAsync($"INSERT INTO [{schema}].[{table}] ({string.Join(",", escaped)}) VALUES ({string.Join(",", values)});");
            }
        }
    }

    private static async Task ExportMySqlAsync(string cs, string db, string output, Action<string>? progress, CancellationToken ct)
    {
        await using var connection = new MySqlConnection(cs);
        await connection.OpenAsync(ct);
        await using var writer = new StreamWriter(output, false, new UTF8Encoding(false));
        await writer.WriteLineAsync($"-- YBackup MySQL export: {db}");
        await using var tablesCommand = connection.CreateCommand();
        tablesCommand.CommandText = "SELECT TABLE_NAME FROM information_schema.tables WHERE table_schema=@db AND table_type='BASE TABLE' ORDER BY TABLE_NAME";
        tablesCommand.Parameters.AddWithValue("@db", db);
        var tables = new List<string>();
        await using (var reader = await tablesCommand.ExecuteReaderAsync(ct)) while (await reader.ReadAsync(ct)) tables.Add(reader.GetString(0));
        foreach (var table in tables)
        {
            ct.ThrowIfCancellationRequested(); progress?.Invoke($"Exportando {table}…");
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT * FROM `{table.Replace("`", "``")}`";
            await using var rows = await command.ExecuteReaderAsync(ct);
            var columns = Enumerable.Range(0, rows.FieldCount).Select(rows.GetName).ToArray();
            while (await rows.ReadAsync(ct))
            {
                var values = Enumerable.Range(0, rows.FieldCount).Select(i => SqlLiteral(rows.GetValue(i)));
                var escaped = columns.Select(c => $"`{c.Replace("`", "``")}`");
                await writer.WriteLineAsync($"INSERT INTO `{table}` ({string.Join(",", escaped)}) VALUES ({string.Join(",", values)});");
            }
        }
    }

    private static string SqlLiteral(object value) => value switch
    {
        DBNull => "NULL", byte[] data => $"0x{Convert.ToHexString(data)}", bool b => b ? "1" : "0",
        string s => $"'{s.Replace("'", "''", StringComparison.Ordinal)}'", DateTime date => $"'{date:yyyy-MM-dd HH:mm:ss.ffffff}'",
        DateTimeOffset date => $"'{date:yyyy-MM-dd HH:mm:ss.ffffff zzz}'", IFormattable formattable => formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        _ => $"'{value.ToString()?.Replace("'", "''", StringComparison.Ordinal)}'"
    };
}
