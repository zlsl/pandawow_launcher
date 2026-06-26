using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PandaWOW.Launcher.Networking;

public sealed partial class RaidLogsClient : IDisposable
{
    public const string BaseAddress = "https://logs.pandawow.me";
    public const string IphoneUserAgent =
        "Mozilla/5.0 (iPhone; CPU iPhone OS 17_5 like Mac OS X) "
        + "AppleWebKit/605.1.15 (KHTML, like Gecko) "
        + "Version/17.5 Mobile/15E148 Safari/604.1";

    private const int MaximumResponseBytes = 8 * 1024 * 1024;
    private readonly CookieContainer _cookies = new();
    private readonly HttpClient _httpClient;
    private readonly SemaphoreSlim _challengeLock = new(1, 1);

    public RaidLogsClient(LauncherApiOptions options)
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression =
                DecompressionMethods.GZip
                | DecompressionMethods.Deflate
                | DecompressionMethods.Brotli,
            AllowAutoRedirect = true,
            CookieContainer = _cookies,
            UseCookies = true,
            UseProxy = options.Proxy is not null,
            Proxy = options.Proxy
        };
        _httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri(BaseAddress),
            Timeout = TimeSpan.FromSeconds(60)
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(IphoneUserAgent);
        _httpClient.DefaultRequestHeaders.AcceptLanguage.ParseAdd(
            "ru-RU,ru;q=0.9,en;q=0.7");
        _httpClient.DefaultRequestHeaders.Accept.ParseAdd(
            "application/json,text/plain,*/*");
    }

    public Task<RaidLogsResponse<List<RaidLogSummaryDto>>> GetLatestAsync(
        int page,
        int difficultyId,
        int realmId,
        CancellationToken cancellationToken = default) =>
        GetJsonAsync(
            $"/api/raidLogs?perPage=20&page={page}"
            + $"&difficultyId={difficultyId}&realmId={realmId}",
            RaidLogsJsonContext.Default.RaidLogsResponseListRaidLogSummaryDto,
            cancellationToken);

    public Task<RaidLogsResponse<List<RaidRankingEntryDto>>> GetEncounterAsync(
        int encounterId,
        int page,
        int difficultyId,
        int realmId,
        int roleId,
        int? classId,
        int? specId,
        string sortColumn,
        string sortDirection,
        CancellationToken cancellationToken = default)
    {
        var playerData = classId is null
            ? string.Empty
            : Uri.EscapeDataString(
                specId is null
                    ? $"{{\"playerClass\":{classId.Value}}}"
                    : $"{{\"playerClass\":{classId.Value},\"specId\":{specId.Value}}}");
        var orderBy = Uri.EscapeDataString(
            $"{{\"column\":\"{sortColumn}\",\"direction\":\"{sortDirection}\"}}");
        var uri = $"/api/raidLogs/encounter/{encounterId}"
                  + $"?perPage=20&page={page}&difficultyId={difficultyId}"
                  + $"&realmId={realmId}&roleId={roleId}&orderBy={orderBy}";
        if (playerData.Length > 0)
        {
            uri += $"&playerData={playerData}";
        }

        return GetJsonAsync(
            uri,
            RaidLogsJsonContext.Default.RaidLogsResponseListRaidRankingEntryDto,
            cancellationToken);
    }

    public Task<RaidLogsResponse<RaidFightResponseDto>> GetFightAsync(
        int realmId,
        int logId,
        CancellationToken cancellationToken = default) =>
        GetJsonAsync(
            $"/api/raidLogs/{realmId}/{logId}",
            RaidLogsJsonContext.Default.RaidLogsResponseRaidFightResponseDto,
            cancellationToken);

    public Task<RaidLogsResponse<List<RaidPlayerSearchDto>>> SearchPlayersAsync(
        string text,
        CancellationToken cancellationToken = default) =>
        GetJsonAsync(
            $"/api/players/search?name={Uri.EscapeDataString(text)}",
            RaidLogsJsonContext.Default.RaidLogsResponseListRaidPlayerSearchDto,
            cancellationToken);

    public Task<RaidLogsResponse<RaidPlayerDto>> GetPlayerAsync(
        int realmId,
        int playerGuid,
        CancellationToken cancellationToken = default) =>
        GetJsonAsync(
            $"/api/players/{realmId}/{playerGuid}",
            RaidLogsJsonContext.Default.RaidLogsResponseRaidPlayerDto,
            cancellationToken);

    public Task<RaidLogsResponse<List<RaidPlayerStatDto>>> GetPlayerStatsAsync(
        int realmId,
        int playerGuid,
        int difficultyId,
        string mode,
        int specId,
        int mapId,
        CancellationToken cancellationToken = default) =>
        GetJsonAsync(
            $"/api/players/{realmId}/{playerGuid}/stats"
            + $"?difficultyId={difficultyId}&mode={mode}"
            + $"&specId={specId}&mapId={mapId}",
            RaidLogsJsonContext.Default.RaidLogsResponseListRaidPlayerStatDto,
            cancellationToken);

    public Task<RaidLogsResponse<List<RaidLogSummaryDto>>> GetPlayerLatestAsync(
        int realmId,
        int playerGuid,
        int page,
        CancellationToken cancellationToken = default) =>
        GetJsonAsync(
            $"/api/players/{realmId}/{playerGuid}/latest?page={page}",
            RaidLogsJsonContext.Default.RaidLogsResponseListRaidLogSummaryDto,
            cancellationToken);

    public async Task<byte[]?> GetBytesAsync(
        string uriText,
        CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(
                new Uri(BaseAddress),
                uriText,
                out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || (uri.Host is not "logs.pandawow.me"
                and not "db.pandawow.me"))
        {
            return null;
        }

        using var response = await SendAsync(uri.AbsoluteUri, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        if (response.Content.Headers.ContentLength is > MaximumResponseBytes)
        {
            return null;
        }

        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    public void Dispose()
    {
        _httpClient.Dispose();
        _challengeLock.Dispose();
    }

    private async Task<T> GetJsonAsync<T>(
        string relativeUri,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo,
        CancellationToken cancellationToken)
    {
        using var response = await SendAsync(relativeUri, cancellationToken);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is > MaximumResponseBytes)
        {
            throw new InvalidDataException("Raid Logs response is too large.");
        }

        await using var stream =
            await response.Content.ReadAsStreamAsync(cancellationToken);
        return await JsonSerializer.DeserializeAsync(
                   stream,
                   typeInfo,
                   cancellationToken)
               ?? throw new InvalidDataException("Raid Logs returned empty JSON.");
    }

    private async Task<HttpResponseMessage> SendAsync(
        string relativeUri,
        CancellationToken cancellationToken)
    {
        var response = await _httpClient.GetAsync(
            relativeUri,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (!IsChallenge(response.RequestMessage?.RequestUri))
        {
            return response;
        }

        response.Dispose();
        await PassChallengeAsync(cancellationToken);
        return await _httpClient.GetAsync(
            relativeUri,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
    }

    private async Task PassChallengeAsync(CancellationToken cancellationToken)
    {
        await _challengeLock.WaitAsync(cancellationToken);
        try
        {
            using var response = await _httpClient.GetAsync(
                "/",
                HttpCompletionOption.ResponseContentRead,
                cancellationToken);
            var uri = response.RequestMessage?.RequestUri;
            if (!IsChallenge(uri))
            {
                return;
            }

            var query = ParseQuery(uri!.Query);
            if (!query.TryGetValue("cdata", out var cdata)
                || !CookieValueRegex().IsMatch(cdata))
            {
                throw new InvalidDataException(
                    "Raid Logs browser check returned invalid cookie data.");
            }

            _cookies.Add(
                new Uri(BaseAddress),
                new Cookie("PMBC", cdata, "/", "logs.pandawow.me")
                {
                    Secure = true,
                    Expires = DateTime.UtcNow.AddDays(1)
                });
        }
        finally
        {
            _challengeLock.Release();
        }
    }

    private static bool IsChallenge(Uri? uri) =>
        uri is not null
        && uri.Host.Equals("logs.pandawow.me", StringComparison.OrdinalIgnoreCase)
        && uri.AbsolutePath.Equals(
            "/cookies.html",
            StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in query.TrimStart('?').Split('&'))
        {
            var pair = part.Split('=', 2);
            if (pair.Length == 2)
            {
                values[Uri.UnescapeDataString(pair[0])] =
                    Uri.UnescapeDataString(pair[1]);
            }
        }

        return values;
    }

    [GeneratedRegex("^[0-9a-f]{1,256}$")]
    private static partial Regex CookieValueRegex();

}
