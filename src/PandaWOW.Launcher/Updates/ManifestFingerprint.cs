using System.Security.Cryptography;
using System.Text;
using PandaWOW.Launcher.Networking;

namespace PandaWOW.Launcher.Updates;

public static class ManifestFingerprint
{
    public static string Compute(LauncherManifest manifest)
    {
        var builder = new StringBuilder(manifest.Files.Count * 48);
        foreach (var file in manifest.Files.OrderBy(
                     item => item.FileName,
                     StringComparer.Ordinal))
        {
            builder.Append(file.FileName)
                .Append('|')
                .Append(file.Size)
                .Append('|')
                .Append(file.Hash)
                .Append('\n');
        }

        foreach (var path in manifest.Data.LauncherInfo.FilesToDelete
                     .Where(item => !string.IsNullOrWhiteSpace(item))
                     .OrderBy(item => item, StringComparer.Ordinal))
        {
            builder.Append('-')
                .Append(path)
                .Append('\n');
        }

        return Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }
}
