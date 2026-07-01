using System.Globalization;
using System.Text.RegularExpressions;

namespace PandaWOW.Launcher.Bridge;

internal static partial class BridgeNotesTextNormalizer
{
    [GeneratedRegex(@"u([0-9a-fA-F]{4})", RegexOptions.CultureInvariant)]
    private static partial Regex BrokenUnicodePattern();

    public static string Normalize(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value ?? string.Empty;
        }

        if (!value.Contains('u', StringComparison.Ordinal))
        {
            return value;
        }

        if (!BrokenUnicodePattern().IsMatch(value))
        {
            return value;
        }

        return BrokenUnicodePattern().Replace(
            value,
            match => ((char)int.Parse(
                match.Groups[1].Value,
                NumberStyles.HexNumber,
                CultureInfo.InvariantCulture)).ToString());
    }

    public static string NormalizeCharacterKey(string key)
    {
        var separator = key.IndexOf('|');
        if (separator < 0)
        {
            return Normalize(key);
        }

        return $"{Normalize(key[..separator])}|{Normalize(key[(separator + 1)..])}";
    }
}
