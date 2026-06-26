namespace PandaWOW.Launcher.Configuration;

public static class LauncherPaths
{
    public static string WritableDataDirectory
    {
        get
        {
            var overridePath = Environment.GetEnvironmentVariable("PANDAWOW_DATA_DIR");
            if (!string.IsNullOrWhiteSpace(overridePath))
            {
                return overridePath;
            }

            if (IsRunningFromAppImage)
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "PandaWOW.Launcher");
            }

            return AppContext.BaseDirectory;
        }
    }

    public static bool IsRunningFromAppImage =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("APPIMAGE"));

    public static string DefaultGameDirectory
    {
        get
        {
            if (IsRunningFromAppImage)
            {
                var appImagePath = Environment.GetEnvironmentVariable("APPIMAGE");
                if (!string.IsNullOrWhiteSpace(appImagePath))
                {
                    var appImageDirectory = Path.GetDirectoryName(appImagePath);
                    if (!string.IsNullOrWhiteSpace(appImageDirectory))
                    {
                        return appImageDirectory;
                    }
                }
            }

            return AppContext.BaseDirectory;
        }
    }

    public static string ResolveGameDirectory(string? configuredGameDirectory)
    {
        var environmentOverride = Environment.GetEnvironmentVariable("PANDAWOW_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(environmentOverride))
        {
            return environmentOverride;
        }

        if (!string.IsNullOrWhiteSpace(configuredGameDirectory))
        {
            return configuredGameDirectory;
        }

        return DefaultGameDirectory;
    }

    public static void EnsureGameDirectoryConfigured(string gameDirectory)
    {
        if (string.IsNullOrWhiteSpace(gameDirectory))
        {
            throw new InvalidOperationException(
                "Укажите каталог игры в настройках лаунчера.");
        }
    }
}
