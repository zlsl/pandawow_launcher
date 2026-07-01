using System.Collections.Concurrent;
using System.Net;
using Avalonia.Media.Imaging;
using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Networking;

namespace PandaWOW.Launcher.Services;

public sealed class ItemIconService : IDisposable
{
    private const int MaximumIconBytes = 1024 * 1024;
    private const string DefaultIconBaseUrl =
        "https://wow.zamimg.com/images/wow/icons/large/";
    private readonly ConcurrentDictionary<string, Task<Bitmap?>> _memoryCache =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly HttpClient _httpClient;
    private readonly string _cacheDirectory;
    private readonly Uri _baseUri;

    public ItemIconService(
        LauncherApiOptions options,
        string cacheDirectory)
    {
        _cacheDirectory = cacheDirectory;
        _baseUri = new Uri(
            Environment.GetEnvironmentVariable("PANDAWOW_ITEM_ICON_BASE_URL")
            ?? DefaultIconBaseUrl);
        _httpClient = new HttpClient(new HttpClientHandler
        {
            AutomaticDecompression =
                DecompressionMethods.GZip | DecompressionMethods.Deflate,
            UseProxy = options.Proxy is not null,
            Proxy = options.Proxy
        })
        {
            Timeout = TimeSpan.FromSeconds(8)
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(options.UserAgent);
    }

    public Task<Bitmap?> LoadAsync(string? textureName)
    {
        var safeName = NormalizeTextureName(textureName);
        if (safeName is null) return Task.FromResult<Bitmap?>(null);
        return _memoryCache.GetOrAdd(safeName, LoadCoreAsync);
    }

    public void Dispose()
    {
        _httpClient.Dispose();
        foreach (var task in _memoryCache.Values)
        {
            if (task.IsCompletedSuccessfully) task.Result?.Dispose();
        }
    }

    private async Task<Bitmap?> LoadCoreAsync(string textureName)
    {
        var cachePath = Path.Combine(_cacheDirectory, textureName + ".jpg");
        try
        {
            if (File.Exists(cachePath))
            {
                using var cached = File.OpenRead(cachePath);
                return new Bitmap(cached);
            }

            var uri = new Uri(_baseUri, textureName + ".jpg");
            using var response = await _httpClient.GetAsync(
                uri,
                HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is > MaximumIconBytes)
            {
                return null;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync();
            if (bytes.Length is 0 or > MaximumIconBytes) return null;
            Directory.CreateDirectory(_cacheDirectory);
            var temporaryPath = cachePath + ".tmp";
            await File.WriteAllBytesAsync(temporaryPath, bytes);
            File.Move(temporaryPath, cachePath, true);
            using var memory = new MemoryStream(bytes);
            return new Bitmap(memory);
        }
        catch (Exception error) when (
            error is HttpRequestException
            or IOException
            or UnauthorizedAccessException
            or TaskCanceledException
            or ArgumentException)
        {
            LauncherLog.Warning(
                "ItemIcon",
                $"Could not load item icon {textureName}: {error.Message}");
            return null;
        }
    }

    private static string? NormalizeTextureName(string? textureName)
    {
        if (string.IsNullOrWhiteSpace(textureName)) return null;
        var result = textureName.Trim().ToLowerInvariant();
        return result.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '_' or '-')
            ? result
            : null;
    }
}
