using System.Net;

namespace PandaWOW.Launcher.Networking;

public sealed class LauncherApiOptions
{
    public IReadOnlyList<Uri> Hosts { get; init; } =
    [
        new("https://api.pandawow-tools.com"),
        new("https://api.pandawow.me")
    ];

    // Legacy launcher protocol requires this query parameter. Override it with
    // PANDAWOW_API_KEY when the server-side credential is rotated.
    public string ApiKey { get; init; } =
        Environment.GetEnvironmentVariable("PANDAWOW_API_KEY")
        ?? "Jra4H5d63meGY7xr3T8XFN2t";

    public TimeSpan MetadataTimeout { get; init; } = TimeSpan.FromSeconds(15);

    public IWebProxy? Proxy { get; init; } = CreateProxyFromEnvironment();

    public string UserAgent { get; init; } =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) "
        + "AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 "
        + "Safari/537.36 PandaWOW.Launcher/2.0";

    private static IWebProxy? CreateProxyFromEnvironment()
    {
        var address = Environment.GetEnvironmentVariable("PANDAWOW_PROXY");
        if (string.IsNullOrWhiteSpace(address))
        {
            return null;
        }

        var proxy = new WebProxy(address);
        var username = Environment.GetEnvironmentVariable("PANDAWOW_PROXY_USERNAME");
        var password = Environment.GetEnvironmentVariable("PANDAWOW_PROXY_PASSWORD");
        if (!string.IsNullOrWhiteSpace(username))
        {
            proxy.Credentials = new NetworkCredential(username, password);
        }

        return proxy;
    }
}
