using System.Diagnostics;

namespace PandaWOW.Launcher.Services;

public sealed class PlatformService : IPlatformService
{
    public void OpenUrl(Uri uri)
    {
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri)
        {
            UseShellExecute = true
        });
    }
}
