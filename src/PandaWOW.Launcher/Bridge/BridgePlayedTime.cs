namespace PandaWOW.Launcher.Bridge;

internal static class BridgePlayedTime
{
    public static string FormatCompact(long? seconds)
    {
        if (seconds is null or < 0) return "Время в игре неизвестно";

        var value = TimeSpan.FromSeconds(seconds.Value);
        var days = (long)value.TotalDays;
        if (days > 0)
        {
            return $"В игре: {days} д {value.Hours} ч {value.Minutes} мин";
        }
        if (value.Hours > 0)
        {
            return $"В игре: {value.Hours} ч {value.Minutes} мин";
        }
        return $"В игре: {value.Minutes} мин";
    }
}
