using System.Text.Json.Serialization;

namespace PandaWOW.Launcher.Networking;

public sealed class DxvkReleaseDto
{
    [JsonPropertyName("tag_name")]
    public string TagName { get; init; } = string.Empty;

    [JsonPropertyName("draft")]
    public bool Draft { get; init; }

    [JsonPropertyName("prerelease")]
    public bool Prerelease { get; init; }

    [JsonPropertyName("assets")]
    public DxvkReleaseAssetDto[] Assets { get; init; } = [];
}

public sealed class DxvkReleaseAssetDto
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

public sealed record DxvkReleaseInfo(
    string Version,
    string AssetName,
    string DownloadUrl,
    long Size,
    string? Sha256);
