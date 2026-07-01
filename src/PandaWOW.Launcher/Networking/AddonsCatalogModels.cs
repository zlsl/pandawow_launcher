using System.Text.Json.Serialization;

namespace PandaWOW.Launcher.Networking;

public sealed class AddonsCatalogDto
{
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; init; }

    [JsonPropertyName("packId")]
    public string PackId { get; init; } = string.Empty;

    [JsonPropertyName("packName")]
    public string PackName { get; init; } = string.Empty;

    [JsonPropertyName("packVersion")]
    public string PackVersion { get; init; } = string.Empty;

    [JsonPropertyName("release")]
    public AddonsReleaseDto? Release { get; init; }

    [JsonPropertyName("addons")]
    public AddonEntryDto[] Addons { get; init; } = [];
}

public sealed class AddonsReleaseDto
{
    [JsonPropertyName("owner")]
    public string Owner { get; init; } = string.Empty;

    [JsonPropertyName("repo")]
    public string Repo { get; init; } = string.Empty;

    [JsonPropertyName("tag")]
    public string Tag { get; init; } = string.Empty;

    [JsonPropertyName("asset")]
    public string Asset { get; init; } = string.Empty;
}

public sealed class AddonEntryDto
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; init; } = string.Empty;

    [JsonPropertyName("summary")]
    public string Summary { get; init; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; init; } = string.Empty;

    [JsonPropertyName("enabledByDefault")]
    public bool EnabledByDefault { get; init; }

    [JsonPropertyName("folders")]
    public AddonFolderDto[] Folders { get; init; } = [];
}

public sealed class AddonFolderDto
{
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("role")]
    public string Role { get; init; } = string.Empty;
}
