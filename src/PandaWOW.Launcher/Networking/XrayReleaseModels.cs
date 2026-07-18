using System.Text.Json.Serialization;

namespace PandaWOW.Launcher.Networking;

public sealed class XrayReleaseDto
{
    [JsonPropertyName("tag_name")]
    public string TagName { get; init; } = string.Empty;

    [JsonPropertyName("draft")]
    public bool Draft { get; init; }

    [JsonPropertyName("prerelease")]
    public bool Prerelease { get; init; }

    [JsonPropertyName("assets")]
    public XrayReleaseAssetDto[] Assets { get; init; } = [];
}

public sealed class XrayReleaseAssetDto
{
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("browser_download_url")]
    public string BrowserDownloadUrl { get; init; } = string.Empty;

    [JsonPropertyName("size")]
    public long Size { get; init; }

    [JsonPropertyName("digest")]
    public string? Digest { get; init; }
}

public sealed record XrayReleaseInfo(
    string Version,
    string AssetName,
    string DownloadUrl,
    long Size,
    string? Sha256);
