using PandaWOW.Launcher.Diagnostics;

namespace PandaWOW.Launcher.Bridge;

public sealed class BridgeNotesExporter(
    BridgeNotesRepository repository,
    string gameDirectory)
{
    private const string SavedVariablesRelativePath = "WTF/Account";
    private const string SavedVariablesFileName = "pandawow_bridge.lua";

    public BridgeNotesSaveResult TrySave(string accountKey)
    {
        if (GameProcessGuard.IsGameRunning())
        {
            return BridgeNotesSaveResult.CreateBlocked(GameProcessGuard.SaveBlockedMessage);
        }

        var accountId = repository.ResolveAccountId(accountKey);
        if (accountId is null)
        {
            return BridgeNotesSaveResult.Failed("Аккаунт не найден в базе лаунчера.");
        }

        var filePath = ResolveSavedVariablesPath(gameDirectory, accountKey);
        try
        {
            var filePayload = BridgeNotesMerger.CreateEmpty();
            if (File.Exists(filePath))
            {
                var json = LuaSavedVariableReader.TryReadNotes(filePath);
                if (!string.IsNullOrWhiteSpace(json))
                {
                    filePayload = BridgeNotesJson.Parse(json);
                }
            }

            var localPayload = repository.ExportPayload(accountId.Value);
            var merged = BridgeNotesMerger.Merge(filePayload, localPayload);
            LuaSavedVariableWriter.WriteNotes(filePath, BridgeNotesJson.Serialize(merged));
            repository.ImportPayload(accountId.Value, merged);
            repository.MarkSynced(accountId.Value);
            LauncherLog.Info("Bridge", $"Notes saved for account {accountKey}.");
            return BridgeNotesSaveResult.Succeeded(DateTimeOffset.UtcNow);
        }
        catch (Exception error)
        {
            LauncherLog.Error("Bridge", $"Could not save notes for account {accountKey}.", error);
            return BridgeNotesSaveResult.Failed(error.Message);
        }
    }

    public static string ResolveSavedVariablesPath(string gameDirectory, string accountKey)
    {
        return Path.Combine(
            Path.GetFullPath(gameDirectory),
            SavedVariablesRelativePath.Replace('/', Path.DirectorySeparatorChar),
            accountKey,
            "SavedVariables",
            SavedVariablesFileName);
    }
}

public sealed record BridgeNotesSaveResult(
    bool Success,
    bool Blocked,
    string? Message,
    DateTimeOffset? SyncedAt)
{
    public static BridgeNotesSaveResult Succeeded(DateTimeOffset syncedAt) =>
        new(true, false, null, syncedAt);

    public static BridgeNotesSaveResult CreateBlocked(string message) =>
        new(false, true, message, null);

    public static BridgeNotesSaveResult Failed(string message) =>
        new(false, false, message, null);
}
