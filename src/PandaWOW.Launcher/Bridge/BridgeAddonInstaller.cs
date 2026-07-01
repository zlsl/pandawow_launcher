using System.Reflection;
using System.Text;
using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Updates;

namespace PandaWOW.Launcher.Bridge;

internal static class BridgeAddonInstaller
{
    private const string AddonDirectoryName = "pandawow_bridge";

    public static void Synchronize(string gameDirectory, bool enabled)
    {
        if (enabled)
        {
            Install(gameDirectory);
        }
        else
        {
            Uninstall(gameDirectory);
        }
    }

    public static void Install(string gameDirectory)
    {
        var targetDirectory = SafeGamePath.Resolve(
            gameDirectory,
            $"Interface/AddOns/{AddonDirectoryName}");
        Directory.CreateDirectory(targetDirectory);

        WriteResource(
            "PandaWOW.Bridge.pandawow_bridge.toc",
            Path.Combine(targetDirectory, "pandawow_bridge.toc"));
        WriteResource(
            "PandaWOW.Bridge.pandawow_bridge.lua",
            Path.Combine(targetDirectory, "pandawow_bridge.lua"));
        WriteResource(
            "PandaWOW.Bridge.pandawow_bridge_notes.lua",
            Path.Combine(targetDirectory, "pandawow_bridge_notes.lua"));
        WriteResource(
            "PandaWOW.Bridge.pandawow_bridge_notes_ui.lua",
            Path.Combine(targetDirectory, "pandawow_bridge_notes_ui.lua"));

        LauncherLog.Info("Bridge", $"Bridge addon installed at {targetDirectory}.");
    }

    public static void Uninstall(string gameDirectory)
    {
        var targetDirectory = SafeGamePath.Resolve(
            gameDirectory,
            $"Interface/AddOns/{AddonDirectoryName}");
        if (!Directory.Exists(targetDirectory))
        {
            return;
        }

        Directory.Delete(targetDirectory, recursive: true);
        LauncherLog.Info("Bridge", $"Bridge addon removed from {targetDirectory}.");
    }

    private static void WriteResource(string resourceName, string targetPath)
    {
        using var source = Assembly.GetExecutingAssembly()
                               .GetManifestResourceStream(resourceName)
                           ?? throw new InvalidOperationException(
                               $"Embedded bridge resource not found: {resourceName}");
        using var reader = new StreamReader(source, Encoding.UTF8);
        var content = reader.ReadToEnd();

        if (File.Exists(targetPath)
            && string.Equals(
                File.ReadAllText(targetPath, Encoding.UTF8),
                content,
                StringComparison.Ordinal))
        {
            return;
        }

        var temporaryPath = targetPath + ".tmp";
        File.WriteAllText(temporaryPath, content, new UTF8Encoding(false));
        File.Move(temporaryPath, targetPath, true);
    }
}
