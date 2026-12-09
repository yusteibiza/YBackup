using YBackup.Services;

if (args.Length == 2 && args[0] == "--elevated-register-task")
    return await ElevatedTaskRegistration.RunElevatedAsync(args[1]);

if (args.Length != 2 || args[0] != "--run-task" || !Guid.TryParse(args[1], out var taskId))
{
    Console.Error.WriteLine("Uso: YBackup.TaskRunner.exe --run-task <id-de-tarea>");
    return 2;
}

try
{
    await WindowsTaskScheduler.RunAsync(taskId);
    return 0;
}
catch (WindowsTaskScheduler.TaskAlreadyRunningException ex)
{
    Console.WriteLine(ex.Message);
    return 0;
}
catch (Exception ex)
{
    ActivityLog.Add(ex.ToString(), "Error", "Tarea programada");
    Console.Error.WriteLine(ex.Message);
    return 1;
}
