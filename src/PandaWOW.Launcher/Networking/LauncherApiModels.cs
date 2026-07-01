using System.Text.Json.Serialization;

namespace PandaWOW.Launcher.Networking;

public sealed class LauncherDataDto
{
    [JsonPropertyName("news")]
    public List<LauncherNewsDto> News { get; init; } = [];

    [JsonPropertyName("launcherInfo")]
    public LauncherInfoDto LauncherInfo { get; init; } = new();

    [JsonPropertyName("files")]
    public GameFilesDto Files { get; init; } = new();
}

public sealed class LauncherInfoDto
{
    /// <summary>
    /// Legacy metadata owned by the developers of the old launcher.
    /// It is deserialized only to preserve and document the server contract.
    /// This launcher must not use it for version checks or self-updates.
    /// </summary>
    [JsonPropertyName("version")]
    public string LegacyLauncherVersion { get; init; } = string.Empty;

    /// <inheritdoc cref="LegacyLauncherVersion"/>
    [JsonPropertyName("launcherUrl")]
    public string LegacyLauncherUrl { get; init; } = string.Empty;

    [JsonPropertyName("realmList")]
    public string RealmList { get; init; } = string.Empty;

    [JsonPropertyName("realms")]
    public List<string> Realms { get; init; } = [];

    [JsonPropertyName("filesToDelete")]
    public List<string> FilesToDelete { get; init; } = [];
}

public sealed class GameFilesDto
{
    [JsonPropertyName("base")]
    public List<PatchFileDto> Base { get; init; } = [];

    [JsonPropertyName("localized")]
    public List<PatchFileDto> Localized { get; init; } = [];

    [JsonPropertyName("pandaWoWBase")]
    public List<PatchFileDto> PandaWoWBase { get; init; } = [];

    [JsonPropertyName("pandaWoWLocalized")]
    public List<PatchFileDto> PandaWoWLocalized { get; init; } = [];

    public IEnumerable<PatchFileDto> EnumerateAll() =>
        Base.Concat(Localized).Concat(PandaWoWBase).Concat(PandaWoWLocalized);
}

public sealed class PatchFileDto
{
    [JsonPropertyName("fileName")]
    public string FileName { get; init; } = string.Empty;

    [JsonPropertyName("hash")]
    public string Hash { get; init; } = string.Empty;

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;
}

public sealed class LauncherNewsDto
{
    [JsonPropertyName("head")]
    public string Head { get; init; } = string.Empty;

    [JsonPropertyName("body")]
    public string Body { get; init; } = string.Empty;

    [JsonPropertyName("imageUrl")]
    public string ImageUrl { get; init; } = string.Empty;

    [JsonPropertyName("url")]
    public string Url { get; init; } = string.Empty;

    [JsonIgnore]
    public string PublishedAt { get; init; } = string.Empty;
}

public sealed record LauncherManifest(
    Uri SourceHost,
    LauncherDataDto Data,
    IReadOnlyList<PatchFileDto> Files);
