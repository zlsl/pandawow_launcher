using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PandaWOW.Launcher.Networking;

public sealed class WowheadQuestClient : IDisposable
{
    private const int MaximumHtmlBytes = 6 * 1024 * 1024;
    private readonly HttpClient _httpClient;

    public WowheadQuestClient(LauncherApiOptions options)
    {
        _httpClient = new HttpClient(new HttpClientHandler
        {
            AutomaticDecompression =
                DecompressionMethods.GZip | DecompressionMethods.Deflate,
            UseProxy = options.Proxy is not null,
            Proxy = options.Proxy
        })
        {
            Timeout = TimeSpan.FromSeconds(15)
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (iPhone; CPU iPhone OS 17_5 like Mac OS X) "
            + "AppleWebKit/605.1.15 (KHTML, like Gecko) "
            + "Version/17.5 Mobile/15E148 Safari/604.1");
        _httpClient.DefaultRequestHeaders.AcceptLanguage.ParseAdd(
            "ru-RU,ru;q=0.9,en;q=0.7");
        _httpClient.DefaultRequestHeaders.Accept.ParseAdd(
            "text/html,application/xhtml+xml,application/xml;q=0.9,"
            + "image/avif,image/webp,*/*;q=0.8");
        _httpClient.DefaultRequestHeaders.TryAddWithoutValidation(
            "Upgrade-Insecure-Requests",
            "1");
        _httpClient.DefaultRequestHeaders.TryAddWithoutValidation(
            "Sec-Fetch-Dest",
            "document");
        _httpClient.DefaultRequestHeaders.TryAddWithoutValidation(
            "Sec-Fetch-Mode",
            "navigate");
        _httpClient.DefaultRequestHeaders.TryAddWithoutValidation(
            "Sec-Fetch-Site",
            "none");
        _httpClient.DefaultRequestHeaders.TryAddWithoutValidation(
            "Sec-Fetch-User",
            "?1");
    }

    public static Uri GetQuestUri(int questId) =>
        new($"https://www.wowhead.com/mop-classic/ru/quest={questId}");

    public static Uri GetSearchUri(string title) =>
        new("https://www.wowhead.com/mop-classic/ru/search?q="
            + Uri.EscapeDataString(title));

    public async Task<WowheadQuestArticle> GetAsync(
        int questId,
        CancellationToken cancellationToken = default)
    {
        var uri = GetQuestUri(questId);
        using var response = await _httpClient.GetAsync(
            uri,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is > MaximumHtmlBytes)
        {
            throw new InvalidDataException("Wowhead quest page is too large.");
        }

        await using var source =
            await response.Content.ReadAsStreamAsync(cancellationToken);
        using var memory = new MemoryStream();
        var buffer = new byte[64 * 1024];
        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken);
            if (read == 0) break;
            if (memory.Length + read > MaximumHtmlBytes)
            {
                throw new InvalidDataException("Wowhead quest page exceeded size limit.");
            }
            await memory.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        var encoding = HtmlEncoding.Resolve(
            response.Content.Headers.ContentType?.CharSet);
        var html = encoding.GetString(memory.GetBuffer(), 0, checked((int)memory.Length));
        return WowheadQuestHtmlParser.Parse(html, uri);
    }

    public void Dispose() => _httpClient.Dispose();
}

public sealed record WowheadQuestArticle(
    int QuestId,
    string Title,
    string Text,
    Uri SourceUri,
    IReadOnlyList<Uri> ImageUris,
    IReadOnlyList<WowheadQuestComment> Comments,
    WowheadQuestMap? Map,
    IReadOnlyList<WowheadRelatedQuest> RelatedQuests);

public sealed record WowheadQuestComment(string Author, string Text);
public sealed record WowheadQuestMap(
    int ZoneId,
    string Zone,
    IReadOnlyList<WowheadQuestMapPoint> Points);
public sealed record WowheadQuestMapPoint(
    string Name,
    string Kind,
    double X,
    double Y);
public sealed record WowheadRelatedQuest(int Id, string Name, Uri Uri);

internal static partial class WowheadQuestHtmlParser
{
    public static WowheadQuestArticle Parse(string html, Uri sourceUri)
    {
        if (ContainsChallenge(html))
        {
            throw new InvalidDataException("Wowhead returned a browser-check page.");
        }

        var questId = ParseQuestId(sourceUri);
        var title = ExtractTitle(html);
        var content = ExtractClassElement(html, "text")
                      ?? ExtractClassElement(html, "text-content")
                      ?? ExtractMetaContent(html, "description");
        var text = HtmlToText(content ?? string.Empty);
        if (string.IsNullOrWhiteSpace(title) || text.Length < 40)
        {
            throw new InvalidDataException(
                "Wowhead page does not contain readable quest text.");
        }
        var images = ExtractImages(content ?? string.Empty, sourceUri)
            .Concat(ExtractScreenshotImages(html, sourceUri))
            .Distinct()
            .Take(12)
            .ToArray();
        return new WowheadQuestArticle(
            questId,
            title,
            text,
            sourceUri,
            images,
            ExtractComments(html),
            ExtractMap(html),
            ExtractRelatedQuests(html, questId, sourceUri));
    }

    private static bool ContainsChallenge(string html) =>
        html.Contains("cf-chl-", StringComparison.OrdinalIgnoreCase)
        || html.Contains("cloudflare", StringComparison.OrdinalIgnoreCase)
        || html.Contains("cloudfront", StringComparison.OrdinalIgnoreCase)
        || html.Contains("request blocked", StringComparison.OrdinalIgnoreCase)
        || html.Contains("just a moment", StringComparison.OrdinalIgnoreCase);

    private static int ParseQuestId(Uri uri)
    {
        var match = QuestIdRegex().Match(uri.AbsoluteUri);
        return match.Success && int.TryParse(match.Groups[1].Value, out var id)
            ? id
            : 0;
    }

    private static string ExtractTitle(string html)
    {
        var heading = H1Regex().Match(html);
        if (heading.Success) return HtmlToText(heading.Groups[1].Value);
        var title = TitleRegex().Match(html);
        return title.Success
            ? HtmlToText(title.Groups[1].Value)
                .Replace(" - Задание - World of Warcraft", string.Empty)
                .Trim()
            : string.Empty;
    }

    private static string? ExtractMetaContent(string html, string name)
    {
        foreach (Match match in MetaRegex().Matches(html))
        {
            if (match.Groups["name"].Value.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return WebUtility.HtmlDecode(match.Groups["content"].Value);
            }
        }
        foreach (Match match in MetaContentFirstRegex().Matches(html))
        {
            if (match.Groups["name"].Value.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return WebUtility.HtmlDecode(match.Groups["content"].Value);
            }
        }
        return null;
    }

    private static string? ExtractClassElement(string html, string className)
    {
        var opening = OpeningDivRegex().Matches(html).Cast<Match>()
            .FirstOrDefault(match => match.Groups["attrs"].Value
                .Split([' ', '\t', '\r', '\n', '"', '\'', '='],
                    StringSplitOptions.RemoveEmptyEntries)
                .Contains(className, StringComparer.OrdinalIgnoreCase));
        if (opening is null) return null;

        var depth = 1;
        var index = opening.Index + opening.Length;
        while (depth > 0)
        {
            var nextOpen = html.IndexOf("<div", index, StringComparison.OrdinalIgnoreCase);
            var nextClose = html.IndexOf("</div", index, StringComparison.OrdinalIgnoreCase);
            if (nextClose < 0) return null;
            if (nextOpen >= 0 && nextOpen < nextClose)
            {
                depth++;
                index = nextOpen + 4;
            }
            else
            {
                depth--;
                if (depth == 0) return html[(opening.Index + opening.Length)..nextClose];
                index = nextClose + 5;
            }
        }
        return null;
    }

    private static string HtmlToText(string html)
    {
        var value = ScriptRegex().Replace(html, string.Empty);
        value = BreakRegex().Replace(value, "\n");
        value = TagRegex().Replace(value, string.Empty);
        value = WebUtility.HtmlDecode(value).Replace('\u00A0', ' ');
        var lines = value.Split('\n')
            .Select(line => WhitespaceRegex().Replace(line, " ").Trim())
            .Where(line => line.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return string.Join(Environment.NewLine + Environment.NewLine, lines);
    }

    private static IReadOnlyList<Uri> ExtractImages(string html, Uri pageUri)
    {
        var result = new List<Uri>();
        foreach (Match match in ImageRegex().Matches(html))
        {
            var attributes = match.Groups["attrs"].Value;
            var source = GetHtmlAttribute(attributes, "data-src")
                         ?? GetHtmlAttribute(attributes, "data-original")
                         ?? GetHtmlAttribute(attributes, "src");
            if (string.IsNullOrWhiteSpace(source)
                || source.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                || source.Contains("logo", StringComparison.OrdinalIgnoreCase)
                || source.Contains("icon", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (source.StartsWith("//", StringComparison.Ordinal))
            {
                source = "https:" + source;
            }
            if (Uri.TryCreate(pageUri, WebUtility.HtmlDecode(source), out var uri)
                && uri.Scheme is "http" or "https"
                && !result.Contains(uri))
            {
                result.Add(uri);
            }
        }
        return result.Take(12).ToArray();
    }

    private static string? GetHtmlAttribute(string attributes, string name)
    {
        var match = Regex.Match(
            attributes,
            $@"\b{Regex.Escape(name)}\s*=\s*[""'](?<value>[^""']+)[""']",
            RegexOptions.IgnoreCase);
        return match.Success ? match.Groups["value"].Value : null;
    }

    private static IReadOnlyList<WowheadQuestComment> ExtractComments(string html)
    {
        var block = Regex.Match(
            html,
            @"<noscript><div id=""user-comments"".*?</noscript>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!block.Success) return [];
        return CommentRegex().Matches(block.Value)
            .Cast<Match>()
            .Select(match => new WowheadQuestComment(
                HtmlToText(match.Groups["author"].Value),
                HtmlToText(match.Groups["body"].Value)))
            .Where(comment => comment.Text.Length > 0)
            .Take(40)
            .ToArray();
    }

    private static WowheadQuestMap? ExtractMap(string html)
    {
        const string marker = "new Mapper(";
        var start = html.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0) return null;
        var json = ReadBalancedJson(html, start + marker.Length);
        if (json is null) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("objectives", out var objectives)
                || objectives.ValueKind != JsonValueKind.Object) return null;
            var zoneProperty = objectives.EnumerateObject().FirstOrDefault();
            if (zoneProperty.Value.ValueKind != JsonValueKind.Object) return null;
            var zone = zoneProperty.Value.TryGetProperty("zone", out var zoneName)
                ? zoneName.GetString() ?? "Карта"
                : "Карта";
            var points = new List<WowheadQuestMapPoint>();
            if (zoneProperty.Value.TryGetProperty("levels", out var levels)
                && levels.ValueKind == JsonValueKind.Array)
            {
                foreach (var level in levels.EnumerateArray())
                foreach (var entry in level.EnumerateArray())
                {
                    if (!entry.TryGetProperty("coord", out var coordinate)
                        || coordinate.ValueKind != JsonValueKind.Array) continue;
                    var values = coordinate.EnumerateArray().ToArray();
                    if (values.Length < 2) continue;
                    points.Add(new WowheadQuestMapPoint(
                        entry.TryGetProperty("name", out var name)
                            ? name.GetString() ?? "Точка"
                            : "Точка",
                        entry.TryGetProperty("point", out var kind)
                            ? kind.GetString() ?? "requirement"
                            : "requirement",
                        values[0].GetDouble(),
                        values[1].GetDouble()));
                }
            }
            return new WowheadQuestMap(
                int.TryParse(zoneProperty.Name, out var zoneId) ? zoneId : 0,
                zone,
                points);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IReadOnlyList<WowheadRelatedQuest> ExtractRelatedQuests(
        string html,
        int currentQuestId,
        Uri pageUri)
    {
        var result = new Dictionary<int, WowheadRelatedQuest>();
        var knownNames = ExtractGathererQuestNames(html);
        foreach (Match match in QuestLinkRegex().Matches(html))
        {
            if (!int.TryParse(match.Groups["id"].Value, out var id)
                || id == currentQuestId) continue;
            var name = HtmlToText(match.Groups["name"].Value);
            if (!IsQuestName(name))
            {
                knownNames.TryGetValue(id, out name);
            }
            var displayName = IsQuestName(name) ? name! : $"Задание {id}";
            knownNames[id] = displayName;
            result.TryAdd(
                id,
                new WowheadRelatedQuest(
                    id,
                    displayName,
                    new Uri(pageUri, match.Groups["url"].Value)));
        }
        foreach (Match match in EscapedQuestLinkRegex().Matches(html))
        {
            if (!int.TryParse(match.Groups["id"].Value, out var id)
                || id == currentQuestId
                || result.ContainsKey(id)) continue;
            var name = Regex.Unescape(match.Groups["name"].Value)
                .Replace("\\/", "/")
                .Trim();
            if (!IsQuestName(name))
            {
                knownNames.TryGetValue(id, out name);
            }
            var displayName = IsQuestName(name) ? name! : $"Задание {id}";
            result.Add(
                id,
                new WowheadRelatedQuest(
                    id,
                    displayName,
                    WowheadQuestClient.GetQuestUri(id)));
        }
        return result.Values.Take(30).ToArray();
    }

    private static Dictionary<int, string> ExtractGathererQuestNames(string html)
    {
        const string marker = "WH.Gatherer.addData(5,";
        var result = new Dictionary<int, string>();
        var searchFrom = 0;
        while (true)
        {
            var markerIndex = html.IndexOf(marker, searchFrom, StringComparison.Ordinal);
            if (markerIndex < 0) break;
            var jsonStart = html.IndexOf('{', markerIndex + marker.Length);
            if (jsonStart < 0) break;
            var json = ReadBalancedJson(html, jsonStart);
            searchFrom = jsonStart + 1;
            if (json is null) continue;
            try
            {
                using var document = JsonDocument.Parse(json);
                foreach (var property in document.RootElement.EnumerateObject())
                {
                    if (!int.TryParse(property.Name, out var id)
                        || property.Value.ValueKind != JsonValueKind.Object) continue;
                    var name = GetJsonString(property.Value, "name_ruru")
                               ?? GetJsonString(property.Value, "name_enus");
                    if (IsQuestName(name)) result[id] = name!;
                }
            }
            catch (JsonException)
            {
                // A malformed optional Gatherer block must not break the quest page.
            }
        }
        return result;
    }

    private static string? GetJsonString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var property)
        && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static bool IsQuestName(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && !value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
        && !value.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        && !value.Contains("/quest=", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<Uri> ExtractScreenshotImages(string html, Uri pageUri)
    {
        var match = Regex.Match(
            html,
            @"var\s+lv_screenshots\s*=\s*(?<json>\[.*?\]);",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!match.Success) return [];
        var result = new List<Uri>();
        foreach (Match url in Regex.Matches(
                     match.Groups["json"].Value,
                     @"(?<url>(?:https?:)?\\/\\/[^""']+\.(?:jpg|jpeg|png|webp)[^""']*)",
                     RegexOptions.IgnoreCase))
        {
            var value = url.Groups["url"].Value.Replace("\\/", "/");
            if (value.StartsWith("//", StringComparison.Ordinal)) value = "https:" + value;
            if (Uri.TryCreate(pageUri, value, out var uri)) result.Add(uri);
        }
        return result;
    }

    private static string? ReadBalancedJson(string text, int start)
    {
        var depth = 0;
        var inString = false;
        var escaped = false;
        for (var index = start; index < text.Length; index++)
        {
            var character = text[index];
            if (inString)
            {
                if (escaped) escaped = false;
                else if (character == '\\') escaped = true;
                else if (character == '"') inString = false;
                continue;
            }
            if (character == '"') inString = true;
            else if (character == '{') depth++;
            else if (character == '}' && --depth == 0)
                return text[start..(index + 1)];
        }
        return null;
    }

    [GeneratedRegex(@"quest=(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex QuestIdRegex();
    [GeneratedRegex(@"<h1[^>]*>(.*?)</h1>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex H1Regex();
    [GeneratedRegex(@"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TitleRegex();
    [GeneratedRegex(@"<meta[^>]+(?:name|property)\s*=\s*[""'](?<name>[^""']+)[""'][^>]+content\s*=\s*[""'](?<content>[^""']*)[""'][^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex MetaRegex();
    [GeneratedRegex(@"<meta[^>]+content\s*=\s*[""'](?<content>[^""']*)[""'][^>]+(?:name|property)\s*=\s*[""'](?<name>[^""']+)[""'][^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex MetaContentFirstRegex();
    [GeneratedRegex(@"<div(?<attrs>[^>]*)>", RegexOptions.IgnoreCase)]
    private static partial Regex OpeningDivRegex();
    [GeneratedRegex(@"<img(?<attrs>[^>]*)>", RegexOptions.IgnoreCase)]
    private static partial Regex ImageRegex();
    [GeneratedRegex(@"<div class=""user-post-[^""]*"">\s*<h3[^>]*>Комментарий от <b>(?<author>.*?)</b></h3>(?<body>.*?)(?=</div>)", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex CommentRegex();
    [GeneratedRegex(@"<a\s+href=[""'](?<url>[^""']*?/quest=(?<id>\d+)[^""']*)[""'][^>]*>(?<name>.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex QuestLinkRegex();
    [GeneratedRegex(@"\\?/mop-classic\\?/ru\\?/quest=(?<id>\d+)[^\]]*\\?\](?<name>[^\\\[]+)", RegexOptions.IgnoreCase)]
    private static partial Regex EscapedQuestLinkRegex();
    [GeneratedRegex(@"<(script|style)[^>]*>.*?</\1>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ScriptRegex();
    [GeneratedRegex(@"<\s*(br|p|div|li|h[1-6]|tr)[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex BreakRegex();
    [GeneratedRegex(@"<[^>]+>", RegexOptions.Singleline)]
    private static partial Regex TagRegex();
    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
