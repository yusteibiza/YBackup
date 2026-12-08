namespace YBackup.Services;

internal static class ExternalLinkService
{
    public static async Task<bool> OpenAsync(Uri uri)
    {
        if (uri.Scheme is not ("http" or "https")) return false;

        try
        {
            if (await Windows.System.Launcher.LaunchUriAsync(uri)) return true;
        }
        catch
        {
            // Fall through to the Windows shell when the WinUI launcher cannot
            // dispatch the URI (for example, in an unpackaged desktop build).
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri)
            {
                UseShellExecute = true
            });
            return true;
        }
        catch
        {
            return false;
        }
    }
}
