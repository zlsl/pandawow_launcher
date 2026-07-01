using System.Diagnostics;

namespace PandaWOW.Launcher.Bridge;

public static class GameProcessGuard
{
    private static readonly string[] ProcessNames = ["PandaWoW-64", "PandaWoW-32"];

    public static bool IsGameRunning()
    {
        foreach (var processName in ProcessNames)
        {
            foreach (var process in Process.GetProcessesByName(processName))
            {
                using (process)
                {
                    return true;
                }
            }
        }

        return false;
    }

    public const string SaveBlockedMessage =
        "Клиент PandaWoW запущен — сохранение в файл невозможно. "
        + "Данные будут перезаписаны клиентом при выходе из игры.";
}
