using System.Text.Json.Serialization;

namespace PandaWOW.Launcher.Configuration;

public sealed class LauncherConfiguration
{
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; init; } = 1;

    [JsonPropertyName("gameDirectory")]
    public string GameDirectory { get; set; } = string.Empty;

    [JsonPropertyName("launcherLanguage")]
    public string LauncherLanguage { get; set; } = string.Empty;

    [JsonPropertyName("gameLanguage")]
    public string GameLanguage { get; set; } = string.Empty;

    [JsonPropertyName("use32BitClient")]
    public bool Use32BitClient { get; set; }

    [JsonPropertyName("enableConsole")]
    public bool EnableConsole { get; set; }

    [JsonPropertyName("graphicsApi")]
    public string GraphicsApi { get; set; } = "auto";

    [JsonPropertyName("enableDxvk")]
    public bool EnableDxvk { get; set; }

    [JsonPropertyName("dxvkHud")]
    public bool DxvkHud { get; set; }

    [JsonPropertyName("transferGameData")]
    public bool TransferGameData { get; set; } = true;

    [JsonPropertyName("bridgeAddonDebug")]
    public bool BridgeAddonDebug { get; set; }

    [JsonPropertyName("dxvkVersion")]
    public string? DxvkVersion { get; set; }

    [JsonPropertyName("clientInstalled")]
    public bool ClientInstalled { get; set; }

    [JsonPropertyName("verifiedManifestFingerprint")]
    public string? VerifiedManifestFingerprint { get; set; }

    [JsonPropertyName("preferredDownloadMirror")]
    public string? PreferredDownloadMirror { get; set; }

    [JsonPropertyName("wineVersion")]
    public string? WineVersion { get; set; }

    [JsonPropertyName("xrayVersion")]
    public string? XrayVersion { get; set; }

    [JsonPropertyName("accountLogin")]
    public string? AccountLogin { get; set; }

    [JsonPropertyName("accountPassword")]
    public string? AccountPassword { get; set; }

    [JsonPropertyName("accounts")]
    public List<LauncherAccountConfiguration> Accounts { get; set; } = [];

    [JsonPropertyName("selectedAccountId")]
    public string? SelectedAccountId { get; set; }

    [JsonPropertyName("selectedRealm")]
    public string? SelectedRealm { get; set; }

    [JsonPropertyName("logonHost")]
    public string LogonHost { get; set; } = LauncherLogonHosts.Default;

    [JsonPropertyName("addonsPackVersion")]
    public string? AddonsPackVersion { get; set; }

    [JsonPropertyName("enabledAddonIds")]
    public List<string> EnabledAddonIds { get; set; } = [];

    [JsonPropertyName("skippedLauncherVersion")]
    public string? SkippedLauncherVersion { get; set; }

    [JsonPropertyName("vpn")]
    public LauncherVpnConfiguration Vpn { get; set; } = new();
}

public sealed class LauncherAccountConfiguration
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonPropertyName("login")]
    public string Login { get; set; } = string.Empty;

    [JsonPropertyName("password")]
    public string Password { get; set; } = string.Empty;
}

public sealed class LauncherVpnConfiguration
{
    [JsonPropertyName("mode")]
    public string Mode { get; set; } = LauncherVpnModes.Disabled;

    [JsonPropertyName("socks5Host")]
    public string Socks5Host { get; set; } = string.Empty;

    [JsonPropertyName("socks5Port")]
    public int Socks5Port { get; set; } = 1080;

    [JsonPropertyName("socks5Username")]
    public string Socks5Username { get; set; } = string.Empty;

    [JsonPropertyName("socks5Password")]
    public string Socks5Password { get; set; } = string.Empty;

    [JsonPropertyName("xrayLink")]
    public string XrayLink { get; set; } = string.Empty;

    [JsonPropertyName("xrayExecutablePath")]
    public string XrayExecutablePath { get; set; } = string.Empty;
}

public static class LauncherVpnModes
{
    public const string Disabled = "disabled";
    public const string Socks5 = "socks5";
    public const string XrayLink = "xrayLink";

    public static bool IsKnown(string? mode) =>
        string.Equals(mode, Disabled, StringComparison.Ordinal)
        || string.Equals(mode, Socks5, StringComparison.Ordinal)
        || string.Equals(mode, XrayLink, StringComparison.Ordinal);
}

public static class LauncherLogonHosts
{
    public const string Default = "logon.pandawow.me";
    public const string Cdn2 = "cdn2.pandawow.me";

    public static IReadOnlyList<string> All { get; } =
    [
        Default,
        Cdn2
    ];

    public static string Normalize(string? host) =>
        All.FirstOrDefault(item =>
            item.Equals(host?.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? Default;
}
