using System.Text.Json.Serialization;

namespace PandaWOW.Launcher.Bridge;

public sealed class BridgeNotesPayload
{
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;

    [JsonPropertyName("updatedAt")]
    public long UpdatedAt { get; set; }

    [JsonPropertyName("characterNotes")]
    public Dictionary<string, BridgeNotesCollection> CharacterNotes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("generalNotes")]
    public BridgeNotesCollection GeneralNotes { get; set; } = new();
}

public sealed class BridgeNotesCollection
{
    [JsonPropertyName("updatedAt")]
    public long UpdatedAt { get; set; }

    [JsonPropertyName("notes")]
    public List<BridgeNoteRecord> Notes { get; set; } = [];
}

public sealed class BridgeNoteRecord
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("body")]
    public string Body { get; set; } = string.Empty;

    [JsonPropertyName("updatedAt")]
    public long UpdatedAt { get; set; }

    [JsonPropertyName("deleted")]
    public bool Deleted { get; set; }
}

public enum BridgeNotesScope
{
    Character,
    General
}

public sealed record BridgeNoteListItem(
    string Id,
    string Title,
    string Body,
    long UpdatedAt,
    bool Deleted);

public static class BridgeNotesCharacterKey
{
    public static string Format(string realm, string name) => $"{realm}|{name}";

    public static (string Realm, string Name) Parse(string key)
    {
        var separator = key.IndexOf('|');
        if (separator < 0)
        {
            return (string.Empty, key);
        }

        return (key[..separator], key[(separator + 1)..]);
    }
}
