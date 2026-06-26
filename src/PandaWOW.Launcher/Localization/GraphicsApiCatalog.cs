using PandaWOW.Launcher.Localization;

namespace PandaWOW.Launcher.Updates;

public static class GraphicsApiCatalog
{
    public static IReadOnlyList<GraphicsApiOption> CreateOptions(LauncherText text) =>
    [
        new(GameLaunchArguments.AutoCode, text.GraphicsApiAuto),
        new("d3d9", text.GraphicsApiD3d9),
        new("d3d11", text.GraphicsApiD3d11),
        new("opengl", text.GraphicsApiOpenGl)
    ];

    public static GraphicsApiOption Resolve(
        IReadOnlyList<GraphicsApiOption> options,
        string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            code = GameLaunchArguments.AutoCode;
        }

        return options.FirstOrDefault(item =>
                   item.Code.Equals(code, StringComparison.OrdinalIgnoreCase))
               ?? options[0];
    }
}
