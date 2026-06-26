using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Media.Imaging;
using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Networking;

namespace PandaWOW.Launcher.Services;

public sealed class RaidLogsImageService(
    RaidLogsClient client,
    string cacheDirectory)
{
    private const int MaximumImageBytes = 8 * 1024 * 1024;
    private readonly ConcurrentDictionary<string, Task<Bitmap?>> _cache =
        new(StringComparer.OrdinalIgnoreCase);

    public Task<Bitmap?> LoadAsync(
        string relativeUri,
        CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(
                new Uri(RaidLogsClient.BaseAddress),
                relativeUri,
                out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || (uri.Host is not "logs.pandawow.me"
                and not "db.pandawow.me"))
        {
            return Task.FromResult<Bitmap?>(null);
        }

        return _cache.GetOrAdd(
            uri.AbsoluteUri,
            _ => LoadCoreAsync(uri.AbsoluteUri, cancellationToken));
    }

    private async Task<Bitmap?> LoadCoreAsync(
        string relativeUri,
        CancellationToken cancellationToken)
    {
        var cachePath = GetCachePath(relativeUri);
        try
        {
            if (File.Exists(cachePath))
            {
                await using var cached = File.OpenRead(cachePath);
                return new Bitmap(cached);
            }

            var bytes = await client.GetBytesAsync(relativeUri, cancellationToken);
            if (bytes is not { Length: > 0 }
                || bytes.Length > MaximumImageBytes)
            {
                return null;
            }

            Directory.CreateDirectory(cacheDirectory);
            await File.WriteAllBytesAsync(cachePath, bytes, cancellationToken);
            using var memory = new MemoryStream(bytes, writable: false);
            return new Bitmap(memory);
        }
        catch (Exception error) when (
            error is IOException
            or UnauthorizedAccessException
            or HttpRequestException
            or TaskCanceledException
            or ArgumentException)
        {
            LauncherLog.Warning(
                "RaidLogsImage",
                $"Could not load {relativeUri}: {error.Message}");
            return null;
        }
    }

    private string GetCachePath(string relativeUri)
    {
        var hash = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(relativeUri)));
        var extension = Path.GetExtension(relativeUri.Split('?', 2)[0]);
        if (extension.Length is < 2 or > 6)
        {
            extension = ".img";
        }

        return Path.Combine(cacheDirectory, hash + extension);
    }
}
