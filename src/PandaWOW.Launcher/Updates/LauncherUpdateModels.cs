using System.Text.Json.Serialization;

namespace PandaWOW.Launcher.Updates;

public sealed record LauncherUpdateRelease(
    string Tag,
    LauncherReleaseVersion Version,
    string Description,
    Uri ExecutableUri,
    long ExecutableSize,
    string ExpectedSha256,
    Uri? ChecksumUri);

internal sealed class GitHubLauncherReleaseDto
{
    [JsonPropertyName("tag_name")]
    public string TagName { get; init; } = string.Empty;

    [JsonPropertyName("draft")]
    public bool Draft { get; init; }

    [JsonPropertyName("prerelease")]
    public bool Prerelease { get; init; }

    [JsonPropertyName("body")]
    public string Body { get; init; } = string.Empty;

    [JsonPropertyName("assets")]
    public List<GitHubLauncherAssetDto> Assets { get; init; } = [];
}

internal sealed class GitHubLauncherAssetDto
{
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("browser_download_url")]
    public string DownloadUrl { get; init; } = string.Empty;

    [JsonPropertyName("size")]
    public long Size { get; init; }

    [JsonPropertyName("digest")]
    public string? Digest { get; init; }
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(GitHubLauncherReleaseDto))]
internal sealed partial class LauncherUpdateJsonContext : JsonSerializerContext;
