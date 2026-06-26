using System.Text.Json.Serialization;

namespace PandaWOW.Launcher.Updates;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(WineReleaseDto[]))]
[JsonSerializable(typeof(WineReleaseAssetDto[]))]
internal sealed partial class WineReleaseJsonContext : JsonSerializerContext;

internal sealed class WineReleaseDto
{
    [JsonPropertyName("tag_name")]
    public string TagName { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("body")]
    public string Body { get; set; } = string.Empty;

    [JsonPropertyName("assets")]
    public WineReleaseAssetDto[] Assets { get; set; } = [];
}

internal sealed class WineReleaseAssetDto
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("browser_download_url")]
    public string BrowserDownloadUrl { get; set; } = string.Empty;
}
