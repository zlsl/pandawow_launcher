using PandaWOW.Launcher.Diagnostics;

namespace PandaWOW.Launcher.Bridge;

internal static class BridgeStartupService
{
    public static void Run(
        string gameDirectory,
        string configurationFilePath,
        bool transferGameData,
        bool bridgeAddonDebug)
    {
        try
        {
            BridgeAddonInstaller.Synchronize(gameDirectory, transferGameData);
            if (transferGameData)
            {
                BridgeDebugSettingsSynchronizer.Synchronize(gameDirectory, bridgeAddonDebug);
            }
        }
        catch (Exception error)
        {
            LauncherLog.Error(
                "Bridge",
                "Could not synchronize bridge addon state.",
                error);
        }

        try
        {
            var dataDirectory = Path.GetDirectoryName(configurationFilePath)
                                ?? AppContext.BaseDirectory;
            var databasePath = Path.Combine(dataDirectory, "pandawow_bridge.sqlite3");
            var result = new BridgeSavedVariablesScanner(databasePath)
                .Scan(gameDirectory);
            LauncherLog.Info(
                "Bridge",
                $"SavedVariables scan finished. Found={result.FilesFound}, "
                + $"Imported={result.FilesImported}, Failed={result.FilesFailed}, "
                + $"Characters={result.CharactersImported}, Database={databasePath}.");
        }
        catch (Exception error)
        {
            LauncherLog.Error("Bridge", "SavedVariables scan failed.", error);
        }
    }
}

internal sealed record BridgeScanResult(
    int FilesFound,
    int FilesImported,
    int FilesFailed,
    int CharactersImported);
