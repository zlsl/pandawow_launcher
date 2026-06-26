namespace PandaWOW.Launcher.Bridge;

internal static class BridgeNotesMerger
{
    public static BridgeNotesPayload Merge(BridgeNotesPayload? left, BridgeNotesPayload? right)
    {
        left ??= CreateEmpty();
        right ??= CreateEmpty();

        var result = CreateEmpty();
        var characterKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in left.CharacterNotes.Keys) characterKeys.Add(key);
        foreach (var key in right.CharacterNotes.Keys) characterKeys.Add(key);

        foreach (var key in characterKeys)
        {
            left.CharacterNotes.TryGetValue(key, out var leftCollection);
            right.CharacterNotes.TryGetValue(key, out var rightCollection);
            result.CharacterNotes[key] = MergeCollection(leftCollection, rightCollection);
        }

        result.GeneralNotes = MergeCollection(left.GeneralNotes, right.GeneralNotes);
        result.UpdatedAt = Math.Max(
            Math.Max(left.UpdatedAt, right.UpdatedAt),
            Math.Max(
                result.GeneralNotes.UpdatedAt,
                result.CharacterNotes.Values.Select(c => c.UpdatedAt).DefaultIfEmpty(0).Max()));
        return result;
    }

    public static BridgeNotesCollection MergeCollection(
        BridgeNotesCollection? left,
        BridgeNotesCollection? right)
    {
        left ??= new BridgeNotesCollection();
        right ??= new BridgeNotesCollection();

        var mergedNotes = new Dictionary<string, BridgeNoteRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var note in left.Notes)
        {
            if (string.IsNullOrWhiteSpace(note.Id)) continue;
            mergedNotes[note.Id] = Clone(note);
        }

        foreach (var note in right.Notes)
        {
            if (string.IsNullOrWhiteSpace(note.Id)) continue;
            if (!mergedNotes.TryGetValue(note.Id, out var existing)
                || note.UpdatedAt >= existing.UpdatedAt)
            {
                mergedNotes[note.Id] = Clone(note);
            }
        }

        var collection = new BridgeNotesCollection
        {
            Notes = mergedNotes.Values
                .OrderByDescending(note => note.UpdatedAt)
                .ThenBy(note => note.Title, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            UpdatedAt = mergedNotes.Values.Select(note => note.UpdatedAt).DefaultIfEmpty(0).Max()
        };
        collection.UpdatedAt = Math.Max(collection.UpdatedAt, Math.Max(left.UpdatedAt, right.UpdatedAt));
        return collection;
    }

    public static BridgeNotesPayload CreateEmpty() => new()
    {
        SchemaVersion = 1,
        UpdatedAt = 0,
        GeneralNotes = new BridgeNotesCollection(),
        CharacterNotes = new Dictionary<string, BridgeNotesCollection>(StringComparer.OrdinalIgnoreCase)
    };

    private static BridgeNoteRecord Clone(BridgeNoteRecord note) => new()
    {
        Id = note.Id,
        Title = note.Title,
        Body = note.Body,
        UpdatedAt = note.UpdatedAt,
        Deleted = note.Deleted
    };
}
