using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace YBackup.Services;

public static class WindowsTaskScheduler
{
    private static readonly string TaskNamePrefix = "YBackup-";
    private static readonly string TaskDir = Path.Combine(AppDataPaths.RootDirectory, "Tasks");
    private static readonly string RuntimeDir = Path.Combine(TaskDir, "Runtime");

    public sealed class TaskAlreadyRunningException(string taskName) : InvalidOperationException($"La tarea «{taskName}» ya se está ejecutando. Espera a que termine antes de iniciarla otra vez.");

    /// <summary>Returns null when Windows cannot be queried, rather than reporting a false missing task.</summary>
    public static bool? IsRegistered(Guid id)
    {
        if (!OperatingSystem.IsWindows()) return null;
        object? service = null;
        object? folder = null;
        object? registeredTask = null;
        try
        {
            var serviceType = Type.GetTypeFromProgID("Schedule.Service");
            if (serviceType is null) return null;
            service = Activator.CreateInstance(serviceType);
            if (service is null) return null;
            dynamic scheduler = service;
            scheduler.Connect();
            folder = scheduler.GetFolder("\\");
            dynamic taskFolder = folder;
            registeredTask = taskFolder.GetTask(TaskNamePrefix + id.ToString("N"));
            return registeredTask is not null;
        }
        catch (Exception ex) when (unchecked((uint)ex.HResult) == 0x80070002)
        {
            return false;
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            SafeRelease(registeredTask);
            SafeRelease(folder);
            SafeRelease(service);
        }
    }

    private static void SafeRelease(object? value)
    {
        try { if (value is not null && Marshal.IsComObject(value)) Marshal.FinalReleaseComObject(value); }
        catch (Exception) { }
    }

    public static bool IsTaskRunning(Guid id)
    {
        try
        {
            using var probe = TryAcquireExecutionLock(id);
            return probe is null;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public static bool IsStopRequested(Guid id)
    {
        var activeRunId = ReadRuntimeMarker(GetRuntimeStatePath(id));
        return activeRunId is not null && string.Equals(activeRunId, ReadRuntimeMarker(GetStopRequestPath(id)), StringComparison.Ordinal);
    }

    public static bool RequestStop(Guid id)
    {
        if (!IsTaskRunning(id)) return false;
        var activeRunId = ReadRuntimeMarker(GetRuntimeStatePath(id));
        if (activeRunId is null) return false;
        WriteRuntimeMarker(GetStopRequestPath(id), activeRunId);
        return IsTaskRunning(id) && IsStopRequested(id);
    }

    public static void Register(ScheduledBackup task, string windowsPassword, bool saveConfig = true)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("El Programador de tareas solo está disponible en Windows.");
        if (string.IsNullOrEmpty(windowsPassword)) throw new InvalidOperationException("Para ejecutar una tarea aunque la cuenta no haya iniciado sesión, introduce la contraseña de Windows de esa cuenta.");
        var executable = Path.Combine(AppContext.BaseDirectory, "YBackup.TaskRunner.exe");
        if (!File.Exists(executable))
            throw new FileNotFoundException("No se encontró YBackup.TaskRunner.exe junto a YBackup. Compila la distribución con Build.ps1 y ejecuta la aplicación desde la carpeta artifacts/<arquitectura>/<configuración>, donde ambos ejecutables se generan juntos.", executable);
        var user = string.IsNullOrWhiteSpace(task.RunAsUser) ? WindowsIdentity.GetCurrent().Name : task.RunAsUser;
        var configPath = GetConfigPath(task.Id);
        var previousConfig = saveConfig && File.Exists(configPath) ? File.ReadAllBytes(configPath) : null;
        if (saveConfig) SaveTaskConfig(task with { RunAsUser = user });
        var anchorDate = task.CreatedAt == default ? DateTime.Now : task.CreatedAt.LocalDateTime;
        var startTime = TimeOnly.TryParse(task.Time, out var parsedTime) ? parsedTime : new TimeOnly(22, 0);
        anchorDate = anchorDate.Date + startTime.ToTimeSpan();
        object? service = null;
        var comObjects = new List<object>();
        try
        {
            var serviceType = Type.GetTypeFromProgID("Schedule.Service") ?? throw new InvalidOperationException("No está disponible el Programador de tareas de Windows.");
            service = Activator.CreateInstance(serviceType) ?? throw new InvalidOperationException("No se pudo conectar con el Programador de tareas.");
            dynamic scheduler = service;
            scheduler.Connect();
            dynamic folder = scheduler.GetFolder("\\"); comObjects.Add(folder);
            dynamic definition = scheduler.NewTask(0); comObjects.Add(definition);
            definition.RegistrationInfo.Description = $"Copia de seguridad YBackup: {task.Name}";
            definition.Principal.UserId = user;
            definition.Principal.LogonType = 1; // TASK_LOGON_PASSWORD
            definition.Principal.RunLevel = 0; // TASK_RUNLEVEL_LUA; never elevate implicitly
            definition.Settings.Enabled = task.Enabled;
            definition.Settings.StartWhenAvailable = true;
            definition.Settings.WakeToRun = true;
            definition.Settings.DisallowStartIfOnBatteries = false;
            definition.Settings.StopIfGoingOnBatteries = false;
            definition.Settings.ExecutionTimeLimit = "PT0S";
            definition.Settings.MultipleInstances = 2; // IgnoreNew

            var weekly = task.Frequency == "Cada semana";
            var monthly = task.Frequency == "Cada mes";
            dynamic trigger = definition.Triggers.Create(monthly ? 4 : weekly ? 3 : 2);
            comObjects.Add(trigger);
            trigger.StartBoundary = anchorDate.ToString("yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            trigger.Enabled = true;
            if (weekly)
            {
                trigger.WeeksInterval = 1;
                var daysOfWeek = task.WeekdayMask == 0 ? 1 << (int)anchorDate.DayOfWeek : task.WeekdayMask;
                if (daysOfWeek is < 1 or > 127) throw new InvalidOperationException("Selecciona uno o varios días válidos para la tarea semanal.");
                trigger.DaysOfWeek = daysOfWeek;
            }
            else if (monthly) trigger.DaysOfMonth = new[] { anchorDate.Day };

            dynamic action = definition.Actions.Create(0); comObjects.Add(action);
            action.Path = executable;
            action.Arguments = GetTaskArguments(executable, task.Id);
            action.WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(executable))!;
            folder.RegisterTaskDefinition(TaskNamePrefix + task.Id.ToString("N"), definition, 6, user, windowsPassword, 1, null);
        }
        catch (COMException ex)
        {
            if (saveConfig) RestoreTaskConfig(configPath, previousConfig);
            throw RegistrationException(task.Id, user, ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            if (saveConfig) RestoreTaskConfig(configPath, previousConfig);
            throw RegistrationException(task.Id, user, ex);
        }
        catch
        {
            if (saveConfig) RestoreTaskConfig(configPath, previousConfig);
            throw;
        }
        finally
        {
            foreach (var item in comObjects.AsEnumerable().Reverse()) if (Marshal.IsComObject(item)) Marshal.FinalReleaseComObject(item);
            if (service is not null && Marshal.IsComObject(service)) Marshal.FinalReleaseComObject(service);
        }
    }

    private static InvalidOperationException RegistrationException(Guid taskId, string user, Exception ex)
    {
        if (unchecked((uint)ex.HResult) == 0x80070005)
            return new InvalidOperationException($"Windows denegó permiso para modificar la tarea programada «YBackup-{taskId:N}». La tarea ya puede existir con permisos de solo lectura para «{user}». Abre YBackup una vez como administrador para guardar los cambios, o pide a un administrador que conceda a tu cuenta permiso para modificar esa tarea en el Programador de tareas. Detalle: {ex.Message}", ex);

        return new InvalidOperationException($"Windows no pudo registrar la tarea para «{user}». Comprueba la contraseña y que la cuenta tenga permiso para iniciar sesión como tarea. Detalle: {ex.Message}", ex);
    }

    public static void GrantTaskManagement(Guid taskId, string userSid)
    {
        var sid = new SecurityIdentifier(userSid);
        object? service = null;
        object? folder = null;
        object? registeredTask = null;
        try
        {
            var serviceType = Type.GetTypeFromProgID("Schedule.Service") ?? throw new InvalidOperationException("No está disponible el Programador de tareas de Windows.");
            service = Activator.CreateInstance(serviceType) ?? throw new InvalidOperationException("No se pudo conectar con el Programador de tareas.");
            dynamic scheduler = service;
            scheduler.Connect();
            folder = scheduler.GetFolder("\\");
            dynamic taskFolder = folder;
            registeredTask = taskFolder.GetTask(TaskNamePrefix + taskId.ToString("N"))
                ?? throw new InvalidOperationException("La tarea programada ya no existe en Windows.");
            dynamic task = registeredTask;
            var descriptor = new RawSecurityDescriptor((string)task.GetSecurityDescriptor(4));
            var acl = descriptor.DiscretionaryAcl ?? throw new InvalidOperationException("La tarea no tiene una lista de permisos modificable.");
            var entries = acl.Cast<GenericAce>().ToList();
            entries.Add(new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, 0x1f019f, sid, false, null));
            var ordered = entries.OrderBy(GetAceOrder).ToArray();
            var canonicalAcl = new RawAcl(acl.Revision, ordered.Length);
            for (var index = 0; index < ordered.Length; index++) canonicalAcl.InsertAce(index, ordered[index]);
            var updated = new RawSecurityDescriptor(descriptor.ControlFlags, descriptor.Owner,
                descriptor.Group, descriptor.SystemAcl, canonicalAcl);
            task.SetSecurityDescriptor(updated.GetSddlForm(AccessControlSections.Access), 0);
        }
        finally
        {
            SafeRelease(registeredTask);
            SafeRelease(folder);
            SafeRelease(service);
        }
    }

    private static int GetAceOrder(GenericAce ace)
    {
        var inherited = (ace.AceFlags & AceFlags.Inherited) != 0;
        var denied = ace is QualifiedAce qualified && qualified.AceQualifier == AceQualifier.AccessDenied;
        return (inherited ? 2 : 0) + (denied ? 0 : 1);
    }

    public static void SaveTaskConfig(ScheduledBackup task)
    {
        Directory.CreateDirectory(TaskDir);
        var path = GetConfigPath(task.Id);
        var temporary = Path.Combine(TaskDir, $".{task.Id:N}-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(TaskSecretProtector.Protect(task), new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, path, overwrite: true);
        }
        finally { try { File.Delete(temporary); } catch (IOException) { } }
    }

    public static void Remove(Guid id)
    {
        if (!OperatingSystem.IsWindows()) return;
        RunScheduler(new[] { "/Delete", "/TN", TaskNamePrefix + id.ToString("N"), "/F" }, allowFailure: true);
        try { if (File.Exists(GetConfigPath(id))) File.Delete(GetConfigPath(id)); } catch (IOException) { }
    }

    public static async Task RunAsync(Guid id, CancellationToken cancellationToken = default, bool manualRun = false, Action<string>? progress = null)
    {
        using var taskLock = TryAcquireExecutionLock(id);
        if (taskLock is null)
        {
            var runningTask = ScheduleService.LoadBackups().FirstOrDefault(item => item.Id == id);
            var runningName = runningTask?.Name ?? id.ToString("N");
            ActivityLog.Add($"Se omitió una segunda ejecución de «{runningName}» porque ya hay una copia en curso.", "Información", "Tarea programada");
            throw new TaskAlreadyRunningException(runningName);
        }
        Directory.CreateDirectory(RuntimeDir);
        var runId = Guid.NewGuid().ToString("N");
        var runtimeStatePath = GetRuntimeStatePath(id);
        var stopRequestPath = GetStopRequestPath(id);
        TryDeleteRuntimeMarker(stopRequestPath);
        WriteRuntimeMarker(runtimeStatePath, runId);
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var stopMonitor = MonitorStopRequestAsync(stopRequestPath, runId, linkedCancellation);
        var started = DateTimeOffset.Now;
        var detailsId = Guid.NewGuid();
        using var details = new ExecutionDetailsLog(detailsId);
        var task = ScheduleService.LoadBackups().FirstOrDefault(item => item.Id == id);
        var taskName = task?.Name ?? id.ToString("N");
        details.Append($"Inicio de la ejecución: {taskName}");
        ActivityLog.Add($"Se inició la tarea «{taskName}».", "Información", "Tarea programada", detailsId: detailsId);
        var outcome = "Fallida";
        var summary = "La tarea terminó sin producir un resultado.";
        string? outputPath = null;
        int? fileCount = null;
        try
        {
            var result = await RunCoreAsync(id, linkedCancellation.Token, manualRun, details, progress);
            outcome = result.Success ? result.FileIssues.Count > 0 ? "Con avisos" : "Correcta" : "Fallida";
            summary = result.Message;
            outputPath = result.OutputPath;
            fileCount = result.FileCount;
        }
        catch (OperationCanceledException ex)
        {
            outcome = "Cancelada";
            summary = linkedCancellation.IsCancellationRequested
                ? "La operación se canceló por solicitud del usuario."
                : string.IsNullOrWhiteSpace(ex.Message) ? "La ejecución se canceló." : ex.Message;
            throw;
        }
        catch (Exception ex)
        {
            summary = ex.Message;
            throw;
        }
        finally
        {
            linkedCancellation.Cancel();
            try { await stopMonitor; } catch (OperationCanceledException) { }
            if (string.Equals(ReadRuntimeMarker(runtimeStatePath), runId, StringComparison.Ordinal)) TryDeleteRuntimeMarker(runtimeStatePath);
            if (string.Equals(ReadRuntimeMarker(stopRequestPath), runId, StringComparison.Ordinal)) TryDeleteRuntimeMarker(stopRequestPath);
            var finished = DateTimeOffset.Now;
            try
            {
                TaskRunHistory.Add(new TaskRunRecord(id, taskName, started, finished,
                    Math.Max(0, (finished - started).TotalSeconds), outcome, summary, fileCount, outputPath) { Id = detailsId });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                ActivityLog.Add($"No se pudo guardar el historial de ejecuciones de «{taskName}»: {ex.Message}", "Error", "Historial de tarea");
            }
            details.Append($"Resultado: {outcome}. Inicio: {started:dd/MM/yyyy HH:mm:ss}; fin: {finished:dd/MM/yyyy HH:mm:ss}; archivos: {fileCount?.ToString() ?? "sin dato"}. {summary}");
            ActivityLog.Add($"Tarea «{taskName}»: {outcome.ToLowerInvariant()}. Duración: {TimeSpan.FromSeconds(Math.Max(0, (finished - started).TotalSeconds)):hh\\:mm\\:ss}." +
                (fileCount is int count ? $" Archivos procesados: {count:N0}." : "") + $" {summary}", outcome is "Fallida" or "Con avisos" ? "Error" : "Información", "Tarea programada", outputPath, detailsId);
        }
    }

    private static FileStream? TryAcquireExecutionLock(Guid id)
    {
        var directory = Path.Combine(TaskDir, "Locks");
        Directory.CreateDirectory(directory);
        var lockPath = Path.Combine(directory, $"{id:N}.lock");
        try { return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException ex) when (unchecked((uint)ex.HResult) is 0x80070020 or 0x80070021) { return null; }
    }

    private static string GetRuntimeStatePath(Guid id) => Path.Combine(RuntimeDir, $"{id:N}.running");
    private static string GetStopRequestPath(Guid id) => Path.Combine(RuntimeDir, $"{id:N}.stop");

    private static string? ReadRuntimeMarker(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path).Trim() : null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static void WriteRuntimeMarker(string path, string value)
    {
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, value);
            File.Move(temporary, path, overwrite: true);
        }
        finally { TryDeleteRuntimeMarker(temporary); }
    }

    private static void TryDeleteRuntimeMarker(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static async Task MonitorStopRequestAsync(string stopRequestPath, string runId, CancellationTokenSource cancellation)
    {
        while (!cancellation.IsCancellationRequested)
        {
            if (string.Equals(ReadRuntimeMarker(stopRequestPath), runId, StringComparison.Ordinal))
            {
                try { cancellation.Cancel(); } catch (ObjectDisposedException) { }
                return;
            }
            try { await Task.Delay(300, cancellation.Token); }
            catch (OperationCanceledException) { return; }
        }
    }

    private static async Task<OperationResult> RunCoreAsync(Guid id, CancellationToken cancellationToken, bool manualRun, ExecutionDetailsLog details, Action<string>? progress)
    {
        var path = GetConfigPath(id);
        if (!File.Exists(path)) throw new FileNotFoundException("No se encontró la configuración de la tarea.", path);
        var json = await File.ReadAllTextAsync(path, cancellationToken);
        ScheduledBackup? taskConfig = null;
        BackupRequest? legacyRequest = null;
        try { taskConfig = JsonSerializer.Deserialize<ScheduledBackup>(json); if (taskConfig is not null) taskConfig = TaskSecretProtector.Unprotect(taskConfig); } catch (JsonException) { }
        if (taskConfig is null) legacyRequest = JsonSerializer.Deserialize<BackupRequest>(json);
        var request = taskConfig?.Request ?? legacyRequest ?? throw new InvalidDataException("Configuración de tarea vacía.");
        request = request with { TaskFolderName = taskConfig?.Name ?? request.TaskFolderName ?? request.Name };
        if (taskConfig is { Enabled: false } && !manualRun) return new OperationResult(false, "La tarea está desactivada y no puede ejecutarse automáticamente.");
        if (request.DatabaseEngine == DatabaseEngine.None && request.Sources.Count == 0 && !string.IsNullOrWhiteSpace(request.SourceLocation))
            request = request with { Sources = new[] { request.SourceLocation } };
        var started = DateTimeOffset.Now;
        var succeeded = false;
        var summary = "La tarea terminó sin producir un resultado.";
        OperationResult? executionResult = null;
        try
        {
            await RunScriptAsync(request.PreScript, request.PreScriptArguments, request.Destination, cancellationToken);
            executionResult = await BackupExecutionService.CreateAsync(request, line =>
            {
                details.Append(line);
                progress?.Invoke(line);
            }, cancellationToken);
            if (!executionResult.Success) throw new InvalidOperationException(executionResult.Message);
            succeeded = true;
            summary = executionResult.Message;
        }
        catch (OperationCanceledException)
        {
            summary = "La tarea se canceló por solicitud del usuario.";
            throw;
        }
        catch (Exception ex)
        {
            summary = ex.Message;
            ActivityLog.Add($"Falló la tarea «{taskConfig?.Name ?? request.Name}»: {ex.Message}", "Error", "Tarea programada", request.Destination);
            throw;
        }
        finally
        {
            // Always give the post script a chance to clean up after a requested stop.
            try { await RunScriptAsync(request.PostScript, request.PostScriptArguments, request.Destination, CancellationToken.None); }
            catch (Exception ex)
            {
                succeeded = false;
                summary = string.IsNullOrWhiteSpace(summary) ? $"Falló el script posterior: {ex.Message}" : $"{summary}{Environment.NewLine}Falló el script posterior: {ex.Message}";
                ActivityLog.Add(ex.Message, "Error", "Script posterior", request.PostScript);
            }

            if (request.SendEmailOnCompletion && !string.IsNullOrWhiteSpace(request.EmailRecipients))
            {
                var name = taskConfig?.Name ?? request.Name;
                var state = cancellationToken.IsCancellationRequested ? "Cancelada" : succeeded ? executionResult?.FileIssues.Count > 0 ? "Con avisos" : "Correcta" : "Fallida";
                var body = $"Tarea: {name}{Environment.NewLine}Resultado: {state}{Environment.NewLine}Inicio: {started:dd/MM/yyyy HH:mm:ss zzz}{Environment.NewLine}Fin: {DateTimeOffset.Now:dd/MM/yyyy HH:mm:ss zzz}{Environment.NewLine}Destino: {request.Destination}{Environment.NewLine}Detalle: {summary}";
                try
                {
                    await TaskEmailService.SendCompletionAsync(request.EmailRecipients, $"YBackup · {state}: {name}", body, CancellationToken.None);
                    ActivityLog.Add($"Resumen de finalización enviado a {request.EmailRecipients}.", "Información", "Correo", request.Destination);
                }
                catch (Exception ex)
                {
                    ActivityLog.Add($"No se pudo enviar el resumen de «{name}»: {ex.Message}", "Error", "Correo de tarea", request.Destination);
                }
            }
        }
        return executionResult is null ? new OperationResult(false, summary) : executionResult with { Success = succeeded, Message = summary };
    }

    private static async Task RunScriptAsync(string? scriptPath, string? argumentsText, string destination, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(scriptPath)) return;
        var fullPath = Path.GetFullPath(scriptPath);
        if (!File.Exists(fullPath)) throw new FileNotFoundException("No se encontró el script configurado.", fullPath);
        var extension = Path.GetExtension(fullPath).ToLowerInvariant();
        var parsedArguments = ParseWindowsArguments(argumentsText);
        var startInfo = new ProcessStartInfo
        {
            FileName = extension == ".ps1" ? "powershell.exe" : extension is ".cmd" or ".bat" ? "cmd.exe" : throw new InvalidOperationException("Se admiten scripts .ps1, .cmd y .bat."),
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(fullPath)!
        };
        if (extension == ".ps1")
        {
            foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", fullPath }.Concat(parsedArguments).Concat(new[] { "-YBackupDestination", destination }))
                startInfo.ArgumentList.Add(argument);
        }
        else
        {
            // CMD expands percent and delayed-expansion variables even inside
            // quotes. Reject those characters and line breaks in user arguments.
            if (parsedArguments.Any(argument => argument.IndexOfAny(['%', '!', '\r', '\n', '"']) >= 0))
                throw new InvalidOperationException("En scripts .cmd/.bat no se admiten %, !, comillas ni saltos de línea en los parámetros. En PowerShell puedes usarlos.");
            var command = string.Join(" ", new[] { fullPath }.Concat(parsedArguments).Select(QuoteCmdArgument));
            startInfo.Arguments = $"/d /s /c \"{command}\"";
        }
        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("No se pudo iniciar el script.");
        var killOnCancellation = ProcessCancellation.KillOnCancellation(process, ct);
        using (killOnCancellation)
        {
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await ProcessCancellation.WaitForExitAsync(process, ct);
            ActivityLog.Add($"Script {Path.GetFileName(fullPath)} finalizó con código {process.ExitCode}. {await stdout} {await stderr}".Trim(), process.ExitCode == 0 ? "Información" : "Error", "Script previo/posterior", fullPath);
        }
        if (process.ExitCode != 0) throw new InvalidOperationException($"El script {Path.GetFileName(fullPath)} finalizó con código {process.ExitCode}.");
    }

    private static IReadOnlyList<string> ParseWindowsArguments(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<string>();
        var pointer = CommandLineToArgvW(text, out var count);
        if (pointer == IntPtr.Zero) throw new InvalidOperationException("No se pudieron interpretar los parámetros del script.");
        try
        {
            var result = new string[count];
            for (var index = 0; index < count; index++) result[index] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(pointer, index * IntPtr.Size)) ?? string.Empty;
            return result;
        }
        finally { _ = LocalFree(pointer); }
    }

    private static string QuoteCmdArgument(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";

    [DllImport("shell32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CommandLineToArgvW(string commandLine, out int argumentCount);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    private static string GetConfigPath(Guid id) => Path.Combine(TaskDir, $"{id:N}.json");
    private static string GetTaskArguments(string executable, Guid id)
    {
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            var assembly = Environment.GetCommandLineArgs().FirstOrDefault(arg => arg.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(assembly)) throw new InvalidOperationException("No se pudo localizar el ensamblado de YBackup para la tarea.");
            return $"\"{Path.GetFullPath(assembly)}\" --run-task {id:D}";
        }
        return $"--run-task {id:D}";
    }

    private static void RestoreTaskConfig(string path, byte[]? previous)
    {
        try
        {
            if (previous is null) File.Delete(path);
            else File.WriteAllBytes(path, previous);
        }
        catch (IOException) { }
    }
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
