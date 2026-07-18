using PandaWOW.Launcher.Configuration;

namespace PandaWOW.Launcher.Updates;

public sealed class LauncherRuntimeOptions(
    Configuration.LauncherConfiguration configuration)
{
    public string GameDirectory { get; init; } =
        LauncherPaths.ResolveGameDirectory(configuration.GameDirectory);

    public string LauncherLanguage { get; set; } =
        Environment.GetEnvironmentVariable("PANDAWOW_LAUNCHER_LANG")
        ?? configuration.LauncherLanguage;

    public string GameLanguage { get; set; } =
        Environment.GetEnvironmentVariable("PANDAWOW_GAME_LANG")
        ?? configuration.GameLanguage;

    public bool Use32BitClient { get; set; } =
        Environment.GetEnvironmentVariable("PANDAWOW_USE_32BIT") is { } value
            ? string.Equals(value, "1", StringComparison.Ordinal)
            : configuration.Use32BitClient;

    public bool EnableConsole { get; set; } = configuration.EnableConsole;

    public string GraphicsApi { get; set; } =
        string.IsNullOrWhiteSpace(configuration.GraphicsApi)
            ? GameLaunchArguments.AutoCode
            : configuration.GraphicsApi;

    public bool EnableDxvk { get; set; } = configuration.EnableDxvk;

    public bool DxvkHud { get; set; } = configuration.DxvkHud;

    public bool TransferGameData { get; set; } = configuration.TransferGameData;

    public bool BridgeAddonDebug { get; set; } = configuration.BridgeAddonDebug;

    public string? SelectedRealm { get; set; } = configuration.SelectedRealm;
}
