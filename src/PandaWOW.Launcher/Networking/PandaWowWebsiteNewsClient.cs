using System.Net;
using System.Net.Http.Headers;
using PandaWOW.Launcher.Diagnostics;

namespace PandaWOW.Launcher.Networking;

public sealed class PandaWowWebsiteNewsClient : IDisposable
{
    public static readonly Uri NewsPageUri = new("https://pandawow.me/index");

    private const int MaximumHtmlBytes = 4 * 1024 * 1024;
    private readonly HttpClient _httpClient;
    private readonly Dictionary<Uri, string> _articleCache = [];
    private readonly SemaphoreSlim _articleCacheLock = new(1, 1);

    public PandaWowWebsiteNewsClient(LauncherApiOptions options)
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression =
                DecompressionMethods.Brotli
                | DecompressionMethods.GZip
                | DecompressionMethods.Deflate,
            CookieContainer = new CookieContainer(),
            MaxAutomaticRedirections = 10,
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
            new MediaTypeWithQualityHeaderValue("text/html"));
        _httpClient.DefaultRequestHeaders.AcceptLanguage.ParseAdd("ru-RU,ru;q=0.9,en;q=0.5");
    }

    public async Task<IReadOnlyList<LauncherNewsDto>> GetNewsAsync(
        CancellationToken cancellationToken = default)
    {
        LauncherLog.Info("NewsWebsite", $"GET news page {NewsPageUri}");
        var html = await GetHtmlAsync(NewsPageUri, cancellationToken);
        var news = PandaWowNewsHtmlParser.Parse(html, NewsPageUri);
        LauncherLog.Info(
            "NewsWebsite",
            $"Parsed website news. Items={news.Count}.");
        return news;
    }

    public async Task<string> GetArticleTextAsync(
        Uri articleUri,
        CancellationToken cancellationToken = default)
    {
        if (!IsPandaWowArticleUri(articleUri))
        {
            throw new InvalidDataException(
                $"Full article parsing is only supported for {NewsPageUri.Host}/news/show/*.");
        }

        await _articleCacheLock.WaitAsync(cancellationToken);
        try
        {
            if (_articleCache.TryGetValue(articleUri, out var cached))
            {
                return cached;
            }
        }
        finally
        {
            _articleCacheLock.Release();
        }

        LauncherLog.Info("NewsWebsite", $"GET full article {articleUri}");
        var html = await GetHtmlAsync(articleUri, cancellationToken);
        var articleText = PandaWowNewsHtmlParser.ParseArticleText(html);

        await _articleCacheLock.WaitAsync(cancellationToken);
        try
        {
            _articleCache[articleUri] = articleText;
        }
        finally
        {
            _articleCacheLock.Release();
        }

        LauncherLog.Info(
            "NewsWebsite",
            $"Parsed full article {articleUri}. Characters={articleText.Length}.");
        return articleText;
    }

    private async Task<string> GetHtmlAsync(
        Uri uri,
        CancellationToken cancellationToken)
    {
        using var response = await _httpClient.GetAsync(
            uri,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"GET {uri} returned "
                + $"{(int)response.StatusCode} {response.ReasonPhrase}.",
                null,
                response.StatusCode);
        }

        var declaredLength = response.Content.Headers.ContentLength;
        if (declaredLength > MaximumHtmlBytes)
        {
            throw new InvalidDataException(
                $"News page is larger than {MaximumHtmlBytes} bytes.");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream(
            declaredLength is > 0 and <= MaximumHtmlBytes
                ? (int)declaredLength.Value
                : 0);
        var chunk = new byte[32 * 1024];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken);
            if (read == 0)
            {
                break;
            }

            if (buffer.Length + read > MaximumHtmlBytes)
            {
                throw new InvalidDataException(
                    $"News page exceeded {MaximumHtmlBytes} bytes.");
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }

        var charset = response.Content.Headers.ContentType?.CharSet;
        var encoding = HtmlEncoding.Resolve(charset);
        var html = encoding.GetString(buffer.GetBuffer(), 0, checked((int)buffer.Length));
        LauncherLog.Info(
            "NewsWebsite",
            $"HTML loaded from {response.RequestMessage?.RequestUri}. Bytes={buffer.Length}.");
        return html;
    }

    private static bool IsPandaWowArticleUri(Uri uri) =>
        uri.IsAbsoluteUri
        && uri.Scheme is "http" or "https"
        && uri.Host.Equals(NewsPageUri.Host, StringComparison.OrdinalIgnoreCase)
        && uri.AbsolutePath.StartsWith("/news/show/", StringComparison.OrdinalIgnoreCase);

    public void Dispose()
    {
        _articleCacheLock.Dispose();
        _httpClient.Dispose();
    }
}
