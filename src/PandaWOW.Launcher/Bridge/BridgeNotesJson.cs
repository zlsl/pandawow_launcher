using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PandaWOW.Launcher.Bridge;

internal static class BridgeNotesJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = null,
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private static readonly BridgeNotesJsonContext JsonContext = new(Options);

    public static BridgeNotesPayload Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return BridgeNotesMerger.CreateEmpty();
        }

        using var document = JsonDocument.Parse(json);
        return FromDocument(document.RootElement);
    }

    public static string Serialize(BridgeNotesPayload payload)
    {
        payload.SchemaVersion = 1;
        payload.GeneralNotes ??= new BridgeNotesCollection();
        payload.CharacterNotes ??= new Dictionary<string, BridgeNotesCollection>(StringComparer.OrdinalIgnoreCase);
        payload.UpdatedAt = Math.Max(
            payload.UpdatedAt,
            Math.Max(
                payload.GeneralNotes.UpdatedAt,
                payload.CharacterNotes.Values.Select(collection => collection.UpdatedAt).DefaultIfEmpty(0).Max()));
        return JsonSerializer.Serialize(payload, JsonContext.BridgeNotesPayload);
    }

    public static BridgeNotesPayload FromDocument(JsonElement root)
    {
        var payload = new BridgeNotesPayload
        {
            SchemaVersion = root.GetInt32OrDefault("schemaVersion"),
            UpdatedAt = root.GetNullableInt64("updatedAt") ?? 0,
            GeneralNotes = ParseCollection(root, "generalNotes"),
            CharacterNotes = new Dictionary<string, BridgeNotesCollection>(StringComparer.OrdinalIgnoreCase)
        };

        if (payload.SchemaVersion != 1)
        {
            throw new InvalidDataException(
                $"Unsupported notes schema version: {payload.SchemaVersion}.");
        }

        if (root.TryGetProperty("characterNotes", out var characterNotes)
            && characterNotes.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in characterNotes.EnumerateObject())
            {
                var key = BridgeNotesTextNormalizer.NormalizeCharacterKey(property.Name);
                payload.CharacterNotes[key] = ParseCollection(property.Value);
            }
        }

        BridgeNotesPayloadNormalizer.Normalize(payload);
        return payload;
    }

    private static BridgeNotesCollection ParseCollection(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value))
        {
            return new BridgeNotesCollection();
        }

        return ParseCollection(value);
    }

    private static BridgeNotesCollection ParseCollection(JsonElement value)
    {
        var collection = new BridgeNotesCollection
        {
            UpdatedAt = value.GetNullableInt64("updatedAt") ?? 0,
            Notes = []
        };

        if (!value.TryGetProperty("notes", out var notes)
            || notes.ValueKind != JsonValueKind.Array)
        {
            return collection;
        }

        foreach (var noteElement in notes.EnumerateArray())
        {
            var id = noteElement.GetStringOrEmpty("id");
            if (string.IsNullOrWhiteSpace(id)) continue;
            collection.Notes.Add(new BridgeNoteRecord
            {
                Id = id,
                Title = BridgeNotesTextNormalizer.Normalize(noteElement.GetStringOrEmpty("title")),
                Body = BridgeNotesTextNormalizer.Normalize(noteElement.GetStringOrEmpty("body")),
                UpdatedAt = noteElement.GetNullableInt64("updatedAt") ?? 0,
                Deleted = noteElement.GetBooleanOrDefault("deleted")
            });
        }

        return collection;
    }
}

[JsonSerializable(typeof(BridgeNotesPayload))]
internal sealed partial class BridgeNotesJsonContext : JsonSerializerContext;
