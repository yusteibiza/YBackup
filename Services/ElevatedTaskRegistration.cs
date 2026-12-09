using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace YBackup.Services;

public static class ElevatedTaskRegistration
{
    private static readonly UTF8Encoding PipeEncoding = new(false);
    private sealed record RegistrationRequest(ScheduledBackup Task, string Password, bool IsNew, string UserSid);
    private sealed record RegistrationResult(bool Success, string? Error);

    public static async Task RegisterAsync(ScheduledBackup task, string password, bool isNew)
    {
        var pipeName = "YBackup-Register-" + Guid.NewGuid().ToString("N");
        var pipeSecurity = new PipeSecurity();
        var currentSid = WindowsIdentity.GetCurrent().User ?? throw new InvalidOperationException("No se pudo identificar la cuenta de Windows.");
        pipeSecurity.AddAccessRule(new PipeAccessRule(currentSid, PipeAccessRights.FullControl, AccessControlType.Allow));
        pipeSecurity.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        await using var pipe = NamedPipeServerStreamAcl.Create(pipeName, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, pipeSecurity);
        var executable = Path.Combine(AppContext.BaseDirectory, "YBackup.TaskRunner.exe");
        if (!File.Exists(executable)) throw new FileNotFoundException("No se encontró YBackup.TaskRunner.exe junto a YBackup.", executable);
        using var process = Process.Start(new ProcessStartInfo(executable)
        {
            UseShellExecute = true,
            Verb = "runas",
            Arguments = $"--elevated-register-task {pipeName}",
            WorkingDirectory = AppContext.BaseDirectory
        }) ?? throw new InvalidOperationException("No se pudo iniciar YBackup como administrador.");

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var connected = pipe.WaitForConnectionAsync(timeout.Token);
        if (await Task.WhenAny(connected, process.WaitForExitAsync(timeout.Token)) != connected)
            throw new InvalidOperationException("El proceso elevado terminó antes de conectar con YBackup.");
        await connected;
        using var writer = new StreamWriter(pipe, PipeEncoding, 1024, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(pipe, PipeEncoding, false, 1024, leaveOpen: true);
        await writer.WriteLineAsync(JsonSerializer.Serialize(new RegistrationRequest(task, password, isNew, currentSid.Value)));
        string? response;
        try { response = await reader.ReadLineAsync(timeout.Token); }
        catch (IOException ex)
        {
            throw new InvalidOperationException("El proceso elevado cerró la comunicación antes de devolver el resultado. Consulta el registro de actividad para conocer el error.", ex);
        }
        var result = response is null ? null : JsonSerializer.Deserialize<RegistrationResult>(response);
        if (result?.Success != true)
            throw new InvalidOperationException(result?.Error ?? "El proceso elevado no devolvió el resultado del registro.");
        ScheduleService.SaveAfterElevatedRegistration(task, isNew);
    }

    public static async Task<int> RunElevatedAsync(string pipeName)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            await pipe.ConnectAsync(timeout.Token);
            using var reader = new StreamReader(pipe, PipeEncoding, false, 1024, leaveOpen: true);
            using var writer = new StreamWriter(pipe, PipeEncoding, 1024, leaveOpen: true) { AutoFlush = true };
            try
            {
                var line = await reader.ReadLineAsync(timeout.Token);
                var request = line is null ? null : JsonSerializer.Deserialize<RegistrationRequest>(line);
                if (request is null) throw new InvalidOperationException("No se recibió la tarea para registrar.");
                WindowsTaskScheduler.Register(request.Task, request.Password, saveConfig: false);
                WindowsTaskScheduler.GrantTaskManagement(request.Task.Id, request.UserSid);
                await writer.WriteLineAsync(JsonSerializer.Serialize(new RegistrationResult(true, null)));
                return 0;
            }
            catch (Exception ex)
            {
                await writer.WriteLineAsync(JsonSerializer.Serialize(new RegistrationResult(false, ex.Message)));
                return 1;
            }
        }
        catch (Exception ex)
        {
            ActivityLog.Add($"No se pudo registrar la tarea con permisos de administrador: {ex.Message}", "Error", "Programación");
            return 1;
        }
    }
}
