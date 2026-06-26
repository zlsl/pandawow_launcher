namespace PandaWOW.Launcher.Bridge;

internal static class BridgeNotesPayloadNormalizer
{
    public static void Normalize(BridgeNotesPayload payload)
    {
        payload.GeneralNotes ??= new BridgeNotesCollection();
        payload.CharacterNotes ??= new Dictionary<string, BridgeNotesCollection>(StringComparer.OrdinalIgnoreCase);
        NormalizeCollection(payload.GeneralNotes);

        var mergedCharacterNotes =
            new Dictionary<string, BridgeNotesCollection>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, collection) in payload.CharacterNotes)
        {
            var normalizedKey = BridgeNotesTextNormalizer.NormalizeCharacterKey(key);
            var (realm, name) = BridgeNotesCharacterKey.Parse(normalizedKey);
            var canonicalKey = BridgeNotesCharacterKey.Format(
                BridgeNotesTextNormalizer.Normalize(realm),
                BridgeNotesTextNormalizer.Normalize(name));
            if (!mergedCharacterNotes.TryGetValue(canonicalKey, out var target))
            {
                target = new BridgeNotesCollection();
                mergedCharacterNotes[canonicalKey] = target;
            }

            NormalizeCollection(collection);
            mergedCharacterNotes[canonicalKey] = BridgeNotesMerger.MergeCollection(target, collection);
        }

        payload.CharacterNotes = mergedCharacterNotes;
        payload.UpdatedAt = Math.Max(
            payload.UpdatedAt,
            Math.Max(
                payload.GeneralNotes.UpdatedAt,
                mergedCharacterNotes.Values.Select(collection => collection.UpdatedAt).DefaultIfEmpty(0).Max()));
    }

    private static void NormalizeCollection(BridgeNotesCollection collection)
    {
        collection.Notes ??= [];
        foreach (var note in collection.Notes)
        {
            note.Title = BridgeNotesTextNormalizer.Normalize(note.Title);
            note.Body = BridgeNotesTextNormalizer.Normalize(note.Body);
        }
    }
}
