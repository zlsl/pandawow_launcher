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

    [JsonPropertyName("addonsPackVersion")]
    public string? AddonsPackVersion { get; set; }

    [JsonPropertyName("enabledAddonIds")]
    public List<string> EnabledAddonIds { get; set; } = [];

    [JsonPropertyName("skippedLauncherVersion")]
    public string? SkippedLauncherVersion { get; set; }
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
