using PandaWOW.Launcher.Configuration;
using PandaWOW.Launcher.Security;

namespace PandaWOW.Launcher.Updates;

public static class GameLaunchArguments
{
    public const string AutoCode = "auto";

    public static string? Build(
        LauncherConfiguration configuration,
        CredentialProtector credentialProtector,
        bool enableConsole,
        string graphicsApi)
    {
        var parts = new List<string>();

        if (AccountCredentials.TryDecrypt(
                configuration,
                credentialProtector,
                out var login,
                out var password))
        {
            parts.Add("-launcherlogin");
            parts.Add(login);
            parts.Add(password);
        }

        if (enableConsole)
        {
            parts.Add("-console");
        }

        var graphicsArgument = GetGraphicsApiArgument(graphicsApi);
        if (graphicsArgument is not null)
        {
            parts.Add(graphicsArgument);
        }

        return parts.Count == 0 ? null : string.Join(' ', parts);
    }

    public static string? GetGraphicsApiArgument(string? code) =>
        code?.ToLowerInvariant() switch
        {
            "d3d9" => "-d3d9",
            "d3d11" => "-d3d11",
            "opengl" => "-opengl",
            _ => null
        };
}
