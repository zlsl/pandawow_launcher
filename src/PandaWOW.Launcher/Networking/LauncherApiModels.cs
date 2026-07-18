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
    /// Version of the legacy companion launcher distributed by the old launcher
    /// channel. Used during client updates to decide whether to refresh
    /// <c>PandaWoWLauncher.exe</c> in the game directory.
    /// Must not be used for version checks or self-updates of this launcher;
    /// this project updates only via GitHub Releases.
    /// </summary>
    [JsonPropertyName("version")]
    public string LegacyLauncherVersion { get; init; } = string.Empty;

    /// <summary>
    /// Download URL (relative or absolute) for the legacy companion launcher.
    /// Resolved and downloaded into the game directory during client updates.
    /// Must not be used to replace or self-update this launcher binary.
    /// </summary>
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
