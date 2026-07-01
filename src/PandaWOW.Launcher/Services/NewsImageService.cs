using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Media.Imaging;
using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Networking;

namespace PandaWOW.Launcher.Services;

public sealed class NewsImageService : IDisposable
{
    private const int MaximumImageBytes = 12 * 1024 * 1024;
    private readonly ConcurrentDictionary<string, Task<Bitmap?>> _cache =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly HttpClient _httpClient;
    private readonly string _cacheDirectory;

    public NewsImageService(
        LauncherApiOptions options,
        string cacheDirectory)
    {
        _cacheDirectory = cacheDirectory;
        _httpClient = new HttpClient(new HttpClientHandler
        {
            AutomaticDecompression =
                DecompressionMethods.GZip | DecompressionMethods.Deflate,
            UseProxy = true,
            Proxy = options.Proxy
        })
        {
            Timeout = TimeSpan.FromSeconds(20)
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(options.UserAgent);
    }

    public Task<Bitmap?> LoadAsync(
        string imageUrl,
        CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(imageUrl, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https"))
        {
            return Task.FromResult<Bitmap?>(null);
        }

        return _cache.GetOrAdd(
            uri.AbsoluteUri,
            _ => LoadCoreAsync(uri, cancellationToken));
    }

    public void ClearDiskCache()
    {
        if (!Directory.Exists(_cacheDirectory))
        {
            LauncherLog.Info(
                "NewsImage",
                $"Disk cache is already empty: {_cacheDirectory}.");
            return;
        }

        var deletedFiles = 0;
        var failedFiles = 0;
        foreach (var path in Directory.EnumerateFiles(_cacheDirectory))
        {
            try
            {
                File.Delete(path);
                deletedFiles++;
            }
            catch (Exception error) when (
                error is IOException
                or UnauthorizedAccessException)
            {
                failedFiles++;
                LauncherLog.Warning(
                    "NewsImage",
                    $"Could not delete cache file {path}: {error.Message}");
            }
        }

        LauncherLog.Info(
            "NewsImage",
            $"Disk cache cleared. Deleted={deletedFiles}, Failed={failedFiles}, "
            + $"Directory={_cacheDirectory}.");
    }

    public void Dispose()
    {
        _httpClient.Dispose();
        foreach (var task in _cache.Values)
        {
            if (task.IsCompletedSuccessfully)
            {
                task.Result?.Dispose();
            }
        }
    }

    private async Task<Bitmap?> LoadCoreAsync(
        Uri uri,
        CancellationToken cancellationToken)
    {
        var cachePath = GetCachePath(uri);
        try
        {
            var cachedBitmap = TryLoadCachedBitmap(cachePath, uri);
            if (cachedBitmap is not null)
            {
                return cachedBitmap;
            }

            using var response = await _httpClient.GetAsync(
                uri,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            response.EnsureSuccessStatusCode();

            if (response.Content.Headers.ContentLength is > MaximumImageBytes)
            {
                throw new InvalidDataException(
                    $"News image is larger than {MaximumImageBytes} bytes.");
            }

            await using var source =
                await response.Content.ReadAsStreamAsync(cancellationToken);
            using var memory = new MemoryStream();
            var buffer = new byte[64 * 1024];
            while (true)
            {
                var count = await source.ReadAsync(buffer, cancellationToken);
                if (count == 0)
                {
                    break;
                }

                if (memory.Length + count > MaximumImageBytes)
                {
                    throw new InvalidDataException(
                        $"News image exceeded {MaximumImageBytes} bytes.");
                }

                await memory.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
            }

            memory.Position = 0;
            var bitmap = new Bitmap(memory);
            await SaveCacheAsync(
                cachePath,
                memory.GetBuffer().AsMemory(0, checked((int)memory.Length)),
                cancellationToken);
            LauncherLog.Info(
                "NewsImage",
                $"Image downloaded and cached: {uri.GetLeftPart(UriPartial.Path)}, "
                + $"Bytes={memory.Length}.");
            return bitmap;
        }
        catch (Exception error) when (
            error is HttpRequestException
            or IOException
            or UnauthorizedAccessException
            or TaskCanceledException
            or ArgumentException)
        {
            LauncherLog.Warning(
                "NewsImage",
                $"Could not load {uri.GetLeftPart(UriPartial.Path)}: {error.Message}");
            return null;
        }
    }

    private Bitmap? TryLoadCachedBitmap(string cachePath, Uri uri)
    {
        if (!File.Exists(cachePath))
        {
            return null;
        }

        try
        {
            var length = new FileInfo(cachePath).Length;
            if (length is <= 0 or > MaximumImageBytes)
            {
                throw new InvalidDataException(
                    $"Cached image has invalid size: {length} bytes.");
            }

            using var stream = new FileStream(
                cachePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read);
            var bitmap = new Bitmap(stream);
            LauncherLog.Info(
                "NewsImage",
                $"Image loaded from disk cache: {uri.GetLeftPart(UriPartial.Path)}, "
                + $"Bytes={length}.");
            return bitmap;
        }
        catch (Exception error) when (
            error is IOException
            or UnauthorizedAccessException
            or ArgumentException
            or InvalidDataException)
        {
            LauncherLog.Warning(
                "NewsImage",
                $"Invalid cached image {cachePath}; it will be downloaded again: "
                + error.Message);
            TryDeleteCacheFile(cachePath);
            return null;
        }
    }

    private async Task SaveCacheAsync(
        string cachePath,
        ReadOnlyMemory<byte> bytes,
        CancellationToken cancellationToken)
    {
        var temporaryPath = cachePath + ".tmp";
        try
        {
            Directory.CreateDirectory(_cacheDirectory);
            await using (var stream = new FileStream(
                             temporaryPath,
                             FileMode.Create,
                             FileAccess.Write,
                             FileShare.None,
                             64 * 1024,
                             FileOptions.Asynchronous))
            {
                await stream.WriteAsync(bytes, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }

            File.Move(temporaryPath, cachePath, true);
        }
        catch (Exception error) when (
            error is IOException
            or UnauthorizedAccessException)
        {
            LauncherLog.Warning(
                "NewsImage",
                $"Could not save image cache {cachePath}: {error.Message}");
            TryDeleteCacheFile(temporaryPath);
        }
    }

    private string GetCachePath(Uri uri)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri));
        return Path.Combine(_cacheDirectory, Convert.ToHexString(hash) + ".image");
    }

    private static void TryDeleteCacheFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception error) when (
            error is IOException
            or UnauthorizedAccessException)
        {
            LauncherLog.Warning(
                "NewsImage",
                $"Could not delete cache file {path}: {error.Message}");
        }
    }
}
