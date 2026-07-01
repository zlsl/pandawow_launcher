using System.Text;

namespace PandaWOW.Launcher.Networking;

internal static class HtmlEncoding
{
    public static Encoding Resolve(string? charset)
    {
        if (!string.IsNullOrWhiteSpace(charset))
        {
            try
            {
                return Encoding.GetEncoding(charset.Trim(' ', '"', '\''));
            }
            catch (ArgumentException)
            {
                // Fall back to UTF-8 below.
            }
        }

        return Encoding.UTF8;
    }
}
