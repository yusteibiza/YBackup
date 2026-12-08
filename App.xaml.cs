using Microsoft.UI.Xaml;

namespace YBackup;

public partial class App : Application
{
    private Window? _window;
    public static MainWindow? CurrentWindow { get; private set; }

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var commandLine = Environment.GetCommandLineArgs();
        var taskIndex = Array.IndexOf(commandLine, "--run-task");
        if (taskIndex >= 0 && taskIndex + 1 < commandLine.Length && Guid.TryParse(commandLine[taskIndex + 1], out var taskId))
        {
            RunScheduledTask(taskId);
            return;
        }

        _window = new MainWindow();
        CurrentWindow = (MainWindow)_window;
        _window.Activate();
    }

    private static async void RunScheduledTask(Guid taskId)
    {
        try { await Services.WindowsTaskScheduler.RunAsync(taskId); Environment.Exit(0); }
        catch (Exception ex) { Services.ActivityLog.Add(ex.Message, "Error", "Tarea programada"); Environment.Exit(1); }
    }
}
