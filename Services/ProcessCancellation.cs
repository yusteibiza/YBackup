using System.Diagnostics;

namespace YBackup.Services;

internal static class ProcessCancellation
{
    public static CancellationTokenRegistration KillOnCancellation(Process process, CancellationToken cancellationToken) =>
        cancellationToken.Register(static state => TryKill((Process)state!), process);

    public static async Task WaitForExitAsync(Process process, CancellationToken cancellationToken)
    {
        try { await process.WaitForExitAsync(cancellationToken); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            TryKill(process);
            try { await process.WaitForExitAsync(CancellationToken.None); }
            catch (InvalidOperationException) { }
            throw;
        }
    }

    public static async Task KillAndWaitAsync(Process process)
    {
        TryKill(process);
        try { await process.WaitForExitAsync(CancellationToken.None); }
        catch (InvalidOperationException) { }
    }

    private static void TryKill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
        catch (NotSupportedException) { }
    }
}
