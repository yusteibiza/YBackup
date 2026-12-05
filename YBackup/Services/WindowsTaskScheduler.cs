using System.Diagnostics;
using System.Text.Json;

namespace YBackup.Services;

public static class WindowsTaskScheduler
{
    private static readonly string TaskNamePrefix = "YBackup-";
    private static readonly string TaskDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YBackup", "Tasks");

    public static void Register(ScheduledBackup task)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("El Programador de tareas solo está disponible en Windows.");
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("No se pudo determinar el ejecutable de YBackup.");
        Directory.CreateDirectory(TaskDir);
        var configPath = GetConfigPath(task.Id);
        File.WriteAllText(configPath, JsonSerializer.Serialize(task, new JsonSerializerOptions { WriteIndented = true }));
        var taskCommand = GetTaskCommand(executable, task.Id);
        var args = new List<string> { "/Create", "/TN", TaskNamePrefix + task.Id.ToString("N"), "/TR", taskCommand, "/SC", Frequency(task.Frequency) };
        if (task.Frequency == "Cada semana") args.AddRange(new[] { "/D", DateTime.Today.ToString("ddd", System.Globalization.CultureInfo.InvariantCulture).ToUpperInvariant() });
        if (task.Frequency == "Cada mes") args.AddRange(new[] { "/D", DateTime.Today.Day.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        args.AddRange(new[] { "/ST", NormalizeTime(task.Time), "/F", "/RL", "LIMITED" });
        try { RunScheduler(args); }
        catch { try { File.Delete(configPath); } catch (IOException) { } throw; }
    }

    private static string GetTaskCommand(string executable, Guid id)
    {
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            var assembly = Environment.GetCommandLineArgs().FirstOrDefault(arg => arg.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(assembly)) throw new InvalidOperationException("No se pudo localizar el ensamblado de YBackup para la tarea.");
            return $"\"{executable}\" \"{Path.GetFullPath(assembly)}\" --run-task {id:D}";
        }
        return $"\"{executable}\" --run-task {id:D}";
    }

    private static string QuoteArgument(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";

    public static void Remove(Guid id)
    {
        if (!OperatingSystem.IsWindows()) return;
        RunScheduler(new[] { "/Delete", "/TN", TaskNamePrefix + id.ToString("N"), "/F" }, allowFailure: true);
        try { if (File.Exists(GetConfigPath(id))) File.Delete(GetConfigPath(id)); } catch (IOException) { }
    }

    public static async Task RunAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var path = GetConfigPath(id);
        if (!File.Exists(path)) throw new FileNotFoundException("No se encontró la configuración de la tarea.", path);
        var json = await File.ReadAllTextAsync(path, cancellationToken);
        ScheduledBackup? taskConfig = null;
        BackupRequest? legacyRequest = null;
        try { taskConfig = JsonSerializer.Deserialize<ScheduledBackup>(json); } catch (JsonException) { }
        if (taskConfig is null) legacyRequest = JsonSerializer.Deserialize<BackupRequest>(json);
        var request = taskConfig?.Request ?? legacyRequest ?? throw new InvalidDataException("Configuración de tarea vacía.");
        if (taskConfig is { Enabled: false }) return;
        if (request.DatabaseEngine == DatabaseEngine.None && request.Sources.Count == 0 && !string.IsNullOrWhiteSpace(request.SourceLocation))
            request = request with { Sources = new[] { request.SourceLocation } };
        try
        {
            await RunScriptAsync(request.PreScript, request.Destination, cancellationToken);
            OperationResult result;
            if (request.Kind == BackupKind.Differential)
                result = await DifferentialBackupService.CreateAsync(request, line => ActivityLog.Add(line, "Información", "Tarea programada", request.Destination), cancellationToken);
            else
                result = await BackupService.CreateAsync(request, line => ActivityLog.Add(line, "Información", "Tarea programada", request.Destination), cancellationToken);
            if (!result.Success) throw new InvalidOperationException(result.Message);
        }
        finally
        {
            try { await RunScriptAsync(request.PostScript, request.Destination, cancellationToken); }
            catch (Exception ex) { ActivityLog.Add(ex.Message, "Error", "Script posterior", request.PostScript); }
        }
    }

    private static async Task RunScriptAsync(string? scriptPath, string destination, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(scriptPath)) return;
        var fullPath = Path.GetFullPath(scriptPath);
        if (!File.Exists(fullPath)) throw new FileNotFoundException("No se encontró el script configurado.", fullPath);
        var extension = Path.GetExtension(fullPath).ToLowerInvariant();
        var (exe, args) = extension switch
        {
            ".ps1" => ("powershell.exe", new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", fullPath, "-YBackupDestination", destination }),
            ".cmd" or ".bat" => ("cmd.exe", new[] { "/d", "/s", "/c", QuoteArgument(fullPath) }),
            _ => throw new InvalidOperationException("Se admiten scripts .ps1, .cmd y .bat.")
        };
        var startInfo = new ProcessStartInfo(exe) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(fullPath)! };
        foreach (var argument in args) startInfo.ArgumentList.Add(argument);
        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("No se pudo iniciar el script.");
        var stdout = process.StandardOutput.ReadToEndAsync(ct);
        var stderr = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        ActivityLog.Add($"Script {Path.GetFileName(fullPath)} finalizó con código {process.ExitCode}. {await stdout} {await stderr}".Trim(), process.ExitCode == 0 ? "Información" : "Error", "Script previo/posterior", fullPath);
        if (process.ExitCode != 0) throw new InvalidOperationException($"El script {Path.GetFileName(fullPath)} finalizó con código {process.ExitCode}.");
    }

    private static string GetConfigPath(Guid id) => Path.Combine(TaskDir, $"{id:N}.json");
    private static string Frequency(string frequency) => frequency switch { "Cada semana" => "WEEKLY", "Cada mes" => "MONTHLY", _ => "DAILY" };
    private static string NormalizeTime(string time) => TimeOnly.TryParse(time, out var parsed) ? parsed.ToString("HH:mm") : "22:00";
    private static void RunScheduler(IEnumerable<string> arguments, bool allowFailure = false)
    {
        var startInfo = new ProcessStartInfo("schtasks.exe") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);
        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("No se pudo iniciar el Programador de tareas de Windows.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        Task.WhenAll(stdout, stderr, process.WaitForExitAsync()).GetAwaiter().GetResult();
        var output = stdout.GetAwaiter().GetResult();
        var error = stderr.GetAwaiter().GetResult();
        if (process.ExitCode != 0 && !allowFailure)
            throw new InvalidOperationException($"Windows no pudo registrar la tarea. {error} {output}".Trim());
    }
}
