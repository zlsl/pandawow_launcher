using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using PandaWOW.Launcher.Diagnostics;

namespace PandaWOW.Launcher.Networking;

public sealed class LauncherApiClient : ILauncherApiClient, IDisposable
{
    private readonly LauncherApiOptions _options;
    private readonly HttpClient _httpClient;
    private int _preferredHostIndex;

    public LauncherApiClient(LauncherApiOptions options)
    {
        _options = options;
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            UseCookies = true,
            UseProxy = true,
            Proxy = options.Proxy
        };

        _httpClient = new HttpClient(handler)
        {
            Timeout = options.MetadataTimeout
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(options.UserAgent);
        _httpClient.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/json"));
    }

    public async Task<LauncherManifest> GetLauncherDataAsync(
        string launcherLanguage,
        string gameLanguage,
        CancellationToken cancellationToken = default)
    {
        var hostOrder = GetHostOrder().ToArray();
        var attemptErrors = new List<Exception>();
        for (var attempt = 0; attempt < hostOrder.Length; attempt++)
        {
            var index = hostOrder[attempt];
            var host = _options.Hosts[index];
            var uri = BuildUri(
                host,
                "/Launcher/launcher_data",
                ("lang", launcherLanguage),
                ("gameLang", gameLanguage),
                ("api_key", _options.ApiKey));

            OperationDiagnosticsSession.Record(
                "API",
                $"Попытка {attempt + 1}/{hostOrder.Length}: GET {LauncherLog.SafeUri(uri)}");
            try
            {
                LauncherLog.Info(
                    "API",
                    $"GET launcher manifest from {LauncherLog.SafeUri(uri)}");
                var dto = await GetJsonAsync(
                    uri,
                    LauncherJsonContext.Default.LauncherDataDto,
                    cancellationToken);
                var files = NormalizeFiles(dto).ToArray();
                _preferredHostIndex = index;
                OperationDiagnosticsSession.Record(
                    "API",
                    $"Manifest получен с {host}. Files={files.Length}, News={dto.News.Count}.");
                LauncherLog.Info(
                    "API",
                    $"Manifest loaded from {host}. Files={files.Length}, News={dto.News.Count}.");
                return new LauncherManifest(host, dto, files);
            }
            catch (Exception error) when (
                error is HttpRequestException
                or TaskCanceledException
                or JsonException
                or FormatException)
            {
                OperationDiagnosticsSession.Record(
                    "API",
                    $"Хост {host} недоступен",
                    error);
                LauncherLog.Error(
                    "API",
                    $"Manifest request failed for host {host}.",
                    error);
                attemptErrors.Add(error);
            }
        }

        throw new AggregateException(
            "Все API-хосты PandaWOW недоступны или вернули некорректный manifest.",
            attemptErrors);
    }

    public async Task<IReadOnlyList<LauncherNewsDto>> GetNewsAsync(
        string launcherLanguage,
        CancellationToken cancellationToken = default)
    {
        Exception? lastError = null;
        foreach (var index in GetHostOrder())
        {
            var host = _options.Hosts[index];
            var uri = BuildUri(
                host,
                "/Launcher/News",
                ("lang", launcherLanguage),
                ("api_key", _options.ApiKey));

            try
            {
                LauncherLog.Info(
                    "API",
                    $"GET news from {LauncherLog.SafeUri(uri)}");
                var news = await GetJsonAsync(
                    uri,
                    LauncherJsonContext.Default.ListLauncherNewsDto,
                    cancellationToken);
                _preferredHostIndex = index;
                LauncherLog.Info(
                    "API",
                    $"News loaded from {host}. Items={news.Count}.");
                return news;
            }
            catch (Exception error) when (
                error is HttpRequestException
                or TaskCanceledException
                or JsonException)
            {
                LauncherLog.Error(
                    "API",
                    $"News request failed for host {host}.",
                    error);
                lastError = error;
            }
        }

        throw new HttpRequestException(
            "Все API-хосты PandaWOW недоступны при загрузке новостей.",
            lastError);
    }

    public void Dispose() => _httpClient.Dispose();

    private IEnumerable<int> GetHostOrder()
    {
        yield return _preferredHostIndex;
        for (var index = 0; index < _options.Hosts.Count; index++)
        {
            if (index != _preferredHostIndex)
            {
                yield return index;
            }
        }
    }

    private async Task<T> GetJsonAsync<T>(
        Uri uri,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> jsonType,
        CancellationToken cancellationToken)
    {
        using var response = await _httpClient.GetAsync(
            uri,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"GET {uri.GetLeftPart(UriPartial.Path)} returned "
                + $"{(int)response.StatusCode} {response.ReasonPhrase}.",
                null,
                response.StatusCode);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return await JsonSerializer.DeserializeAsync(stream, jsonType, cancellationToken)
               ?? throw new JsonException($"Пустой JSON в ответе {uri.GetLeftPart(UriPartial.Path)}.");
    }

    private static IEnumerable<PatchFileDto> NormalizeFiles(LauncherDataDto dto)
    {
        foreach (var file in dto.Files.EnumerateAll())
        {
            if (string.IsNullOrWhiteSpace(file.FileName)
                || string.IsNullOrWhiteSpace(file.Url)
                || file.Size < 0)
            {
                throw new JsonException("Manifest содержит некорректное описание файла.");
            }

            file.Url = DecodeLegacyUrl(file.Url);
            yield return file;
        }
    }

    private static string DecodeLegacyUrl(string encodedUrl)
    {
        try
        {
            return Encoding.ASCII.GetString(Convert.FromBase64String(encodedUrl));
        }
        catch (FormatException)
        {
            // Позволяет серверу перейти с legacy Base64 на обычные URL.
            return encodedUrl;
        }
    }

    private static Uri BuildUri(
        Uri host,
        string path,
        params (string Name, string Value)[] query)
    {
        var builder = new UriBuilder(new Uri(host, path))
        {
            Query = string.Join(
                '&',
                query.Select(item =>
                    $"{Uri.EscapeDataString(item.Name)}={Uri.EscapeDataString(item.Value)}"))
        };
        return builder.Uri;
    }
}
