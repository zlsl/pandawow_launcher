using PandaWOW.Launcher.Networking;
using PandaWOW.Launcher.Configuration;

namespace PandaWOW.Launcher.Updates;

public sealed class GameConfigurationService
{
    private const string AccountType = "MP";
    private const string DefaultRealmName = "PandaWoW x100";

    public async Task WriteRealmConfigurationAsync(
        string gameDirectory,
        string gameLanguage,
        LauncherInfoDto launcherInfo,
        string logonHost,
        string? selectedRealm = null,
        CancellationToken cancellationToken = default)
    {
        var wtfDirectory = SafeGamePath.Resolve(gameDirectory, "WTF");
        var configPath = SafeGamePath.Resolve(gameDirectory, "WTF/Config.wtf");
        Directory.CreateDirectory(wtfDirectory);

        var lines = File.Exists(configPath)
            ? (await File.ReadAllLinesAsync(configPath, cancellationToken)).ToList()
            :
            [
                $"SET locale \"{gameLanguage}\"",
                $"SET installLocale \"{gameLanguage}\"",
                "SET useHighDefinitionModels \"1\"",
                "SET readTOS \"1\"",
                "SET lastReadTOS \"50407\"",
                "SET readEULA \"1\"",
                "SET lastReadEULA \"50407\"",
                "SET readTerminationWithoutNotice \"1\"",
                "SET lastReadTerminationWithoutNotice \"50407\""
            ];

        ReplaceOrAddSetting(lines, "locale", gameLanguage);
        ReplaceOrAddSetting(lines, "installLocale", gameLanguage);
        EnsureRequiredSettings(lines, selectedRealm);
        EnsurePandaWowLogonSettings(lines, logonHost);

        if (File.Exists(configPath))
        {
            File.SetAttributes(configPath, FileAttributes.Normal);
        }

        await File.WriteAllLinesAsync(configPath, lines, cancellationToken);
    }

    public async Task WriteLocaleAsync(
        string gameDirectory,
        string gameLanguage,
        string logonHost,
        CancellationToken cancellationToken = default)
    {
        var wtfDirectory = SafeGamePath.Resolve(gameDirectory, "WTF");
        var configPath = SafeGamePath.Resolve(gameDirectory, "WTF/Config.wtf");
        Directory.CreateDirectory(wtfDirectory);

        var lines = File.Exists(configPath)
            ? (await File.ReadAllLinesAsync(configPath, cancellationToken)).ToList()
            : [];
        ReplaceOrAddSetting(lines, "locale", gameLanguage);
        ReplaceOrAddSetting(lines, "installLocale", gameLanguage);
        AddSettingIfMissing(lines, "accounttype", AccountType);
        AddSettingIfMissing(lines, "realmName", DefaultRealmName);
        EnsurePandaWowLogonSettings(lines, logonHost);

        if (File.Exists(configPath))
        {
            File.SetAttributes(configPath, FileAttributes.Normal);
        }

        await File.WriteAllLinesAsync(configPath, lines, cancellationToken);
    }

    private static void EnsureRequiredSettings(List<string> lines, string? selectedRealm)
    {
        AddSettingIfMissing(lines, "accounttype", AccountType);
        ReplaceOrAddSetting(
            lines,
            "realmName",
            string.IsNullOrWhiteSpace(selectedRealm)
                ? DefaultRealmName
                : selectedRealm.Trim());
    }

    private static void EnsurePandaWowLogonSettings(List<string> lines, string logonHost)
    {
        var host = LauncherLogonHosts.Normalize(logonHost);
        ReplaceOrAddSetting(lines, "portal", host);
        ReplaceOrAddSetting(lines, "realmlist", host);
    }

    private static void AddSettingIfMissing(
        List<string> lines,
        string name,
        string value)
    {
        if (lines.Any(line =>
                line.TrimStart().StartsWith(
                    $"SET {name} ",
                    StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        lines.Add($"SET {name} \"{value}\"");
    }

    private static void ReplaceOrAddSetting(
        List<string> lines,
        string name,
        string value)
    {
        var replacement = $"SET {name} \"{value}\"";
        var found = false;
        for (var index = 0; index < lines.Count; index++)
        {
            if (!lines[index].TrimStart().StartsWith(
                    $"SET {name} ",
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!found)
            {
                lines[index] = replacement;
                found = true;
            }
            else
            {
                lines.RemoveAt(index--);
            }
        }

        if (!found)
        {
            lines.Add(replacement);
        }
    }
}
