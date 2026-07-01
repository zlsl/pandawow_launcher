namespace PandaWOW.Launcher.Bridge;

internal static class BridgeGuildEventTime
{
    public static long? EstimateOccurredAt(
        long? capturedAtUnix,
        long? yearsAgo,
        long? monthsAgo,
        long? daysAgo,
        long? hoursAgo)
    {
        if (capturedAtUnix is not > 0) return null;

        var reference = DateTimeOffset.FromUnixTimeSeconds(capturedAtUnix.Value);
        var occurred = reference
            .AddYears(-(int)(yearsAgo ?? 0))
            .AddMonths(-(int)(monthsAgo ?? 0))
            .AddDays(-(int)(daysAgo ?? 0))
            .AddHours(-(int)(hoursAgo ?? 0));
        return occurred.ToUnixTimeSeconds();
    }

    public static string FormatOccurredAt(long? occurredAtUnix)
    {
        if (occurredAtUnix is not > 0) return "недавно";
        return DateTimeOffset.FromUnixTimeSeconds(occurredAtUnix.Value)
            .ToLocalTime()
            .ToString("dd.MM.yyyy HH:mm");
    }
}
