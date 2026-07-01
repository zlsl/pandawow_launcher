using System.Reflection;

namespace PandaWOW.Launcher.Updates;

public static class LauncherBuildInfo
{
    public const string DevelopmentTag = "dev";

    public static string Tag { get; } =
        typeof(LauncherBuildInfo).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion
        ?? DevelopmentTag;

    public static bool IsReleaseBuild =>
        LauncherReleaseVersion.TryParse(Tag, out _);
}

public readonly record struct LauncherReleaseVersion(
    int Year,
    int Month,
    int Day) : IComparable<LauncherReleaseVersion>
{
    public static bool TryParse(
        string? value,
        out LauncherReleaseVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var parts = value.Split('.');
        if (parts.Length != 3
            || parts[0].Length != 4
            || parts[1].Length != 2
            || parts[2].Length != 2
            || !int.TryParse(parts[0], out var year)
            || !int.TryParse(parts[1], out var month)
            || !int.TryParse(parts[2], out var day))
        {
            return false;
        }

        try
        {
            _ = new DateOnly(year, month, day);
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }

        version = new LauncherReleaseVersion(year, month, day);
        return true;
    }

    public int CompareTo(LauncherReleaseVersion other)
    {
        var yearComparison = Year.CompareTo(other.Year);
        if (yearComparison != 0)
        {
            return yearComparison;
        }

        var monthComparison = Month.CompareTo(other.Month);
        return monthComparison != 0
            ? monthComparison
            : Day.CompareTo(other.Day);
    }

    public override string ToString() => $"{Year:D4}.{Month:D2}.{Day:D2}";
}
