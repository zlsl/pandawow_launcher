using PandaWOW.Launcher.Diagnostics;

namespace PandaWOW.Launcher.Bridge;

internal static class BridgeDebugSettingsSynchronizer
{
    private const string SavedVariablesRelativePath = "WTF/Account";
    private const string SavedVariablesFileName = "pandawow_bridge.lua";

    public static void Synchronize(string gameDirectory, bool enabled)
    {
        if (GameProcessGuard.IsGameRunning())
        {
            LauncherLog.Info(
                "Bridge",
                "Skipped bridge debug SavedVariables sync because the game is running.");
            return;
        }

        var accountRoot = Path.Combine(
            Path.GetFullPath(gameDirectory),
            SavedVariablesRelativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!Directory.Exists(accountRoot))
        {
            return;
        }

        var updated = 0;
        var created = 0;
        foreach (var accountDirectory in Directory.EnumerateDirectories(accountRoot))
        {
            var filePath = Path.Combine(
                accountDirectory,
                "SavedVariables",
                SavedVariablesFileName);

            if (!File.Exists(filePath))
            {
                if (!enabled)
                {
                    continue;
                }

                try
                {
                    LuaSavedVariableWriter.WriteDebug(filePath, enabled: true);
                    created++;
                }
                catch (Exception error)
                {
                    LauncherLog.Error(
                        "Bridge",
                        $"Could not create bridge debug SavedVariables file {filePath}.",
                        error);
                }

                continue;
            }

            try
            {
                LuaSavedVariableWriter.WriteDebug(filePath, enabled);
                updated++;
            }
            catch (Exception error)
            {
                LauncherLog.Error(
                    "Bridge",
                    $"Could not update bridge debug SavedVariables file {filePath}.",
                    error);
            }
        }

        LauncherLog.Info(
            "Bridge",
            $"Bridge debug SavedVariables synced. Enabled={enabled}, "
            + $"Updated={updated}, Created={created}.");
    }
}
