using System.Net;
using System.Text;

namespace PandaWOW.Launcher.Networking;

public static class PandaWowNewsHtmlParser
{
    public static IReadOnlyList<LauncherNewsDto> Parse(
        string html,
        Uri pageUri)
    {
        ArgumentNullException.ThrowIfNull(html);
        ArgumentNullException.ThrowIfNull(pageUri);

        var grid = FindElementByClass(html, "news_grid");
        if (grid is null)
        {
            throw new InvalidDataException(
                "The PandaWOW page does not contain div.news_grid. "
                + "A browser-check page or changed website markup was returned.");
        }

        var result = new List<LauncherNewsDto>();
        var searchIndex = 0;
        while (TryFindOpeningTag(
                   grid.Value.InnerHtml,
                   "div",
                   searchIndex,
                   "news_card",
                   out var cardTag))
        {
            var cardEnd = FindMatchingClosingTag(
                grid.Value.InnerHtml,
                cardTag.OpenStart,
                "div");
            var cardHtml = grid.Value.InnerHtml[
                cardTag.OpenStart..cardEnd.End];

            var link = TryFindOpeningTag(
                cardHtml,
                "a",
                0,
                "news_card_link",
                out var articleLink)
                ? articleLink
                : default(OpeningTag?);
            var title = GetElementText(cardHtml, "news_card_title");
            var summary = GetElementText(cardHtml, "news_card_text");
            var publishedAt = GetElementText(cardHtml, "news_card_date");
            var imageContainer = FindElementByClass(cardHtml, "news_card_image");
            var image = imageContainer is null
                ? null
                : FindFirstOpeningTag(imageContainer.Value.InnerHtml, "img");

            var articleUrl = ResolveUrl(
                pageUri,
                link is null ? null : GetAttribute(link.Value.OpenTag, "href"));
            var imageUrl = ResolveUrl(
                pageUri,
                image is null ? null : GetAttribute(image.Value.OpenTag, "src"));

            if (!string.IsNullOrWhiteSpace(title)
                && articleUrl is not null)
            {
                result.Add(new LauncherNewsDto
                {
                    Head = title,
                    Body = summary,
                    ImageUrl = imageUrl?.AbsoluteUri ?? string.Empty,
                    Url = articleUrl.AbsoluteUri,
                    PublishedAt = publishedAt
                });
            }

            searchIndex = cardEnd.End;
        }

        if (result.Count == 0)
        {
            throw new InvalidDataException(
                "The PandaWOW news grid contains no valid div.news_card entries.");
        }

        return result;
    }

    public static string ParseArticleText(string html)
    {
        ArgumentNullException.ThrowIfNull(html);

        var content = FindElementByClass(html, "content-box");
        if (content is null)
        {
            throw new InvalidDataException(
                "The PandaWOW article does not contain div.content-box.");
        }

        var text = ConvertArticleHtmlToText(content.Value.InnerHtml);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidDataException(
                "The PandaWOW article div.content-box contains no readable text.");
        }

        return text;
    }

    private static string GetElementText(string html, string className)
    {
        var element = FindElementByClass(html, className);
        return element is null
            ? string.Empty
            : NormalizeText(StripTags(element.Value.InnerHtml));
    }

    private static ElementSlice? FindElementByClass(string html, string className)
    {
        if (!TryFindOpeningTag(
                html,
                null,
                0,
                className,
                out var openingTag))
        {
            return null;
        }

        var closingTag = FindMatchingClosingTag(
            html,
            openingTag.OpenStart,
            openingTag.Name);
        return new ElementSlice(
            html[openingTag.OpenEnd..closingTag.Start],
            closingTag.End);
    }

    private static OpeningTag? FindFirstOpeningTag(string html, string tagName)
    {
        return TryFindOpeningTag(
            html,
            tagName,
            0,
            null,
            out var openingTag)
            ? openingTag
            : null;
    }

    private static bool TryFindOpeningTag(
        string html,
        string? requiredTagName,
        int startIndex,
        string? requiredClass,
        out OpeningTag openingTag)
    {
        var index = startIndex;
        while ((index = html.IndexOf('<', index)) >= 0)
        {
            if (index + 1 >= html.Length
                || html[index + 1] is '/' or '!' or '?')
            {
                index++;
                continue;
            }

            var nameStart = index + 1;
            var nameEnd = nameStart;
            while (nameEnd < html.Length
                   && (char.IsLetterOrDigit(html[nameEnd])
                       || html[nameEnd] is '-' or ':'))
            {
                nameEnd++;
            }

            if (nameEnd == nameStart)
            {
                index++;
                continue;
            }

            var tagEnd = FindTagEnd(html, nameEnd);
            var name = html[nameStart..nameEnd];
            var openTag = html[index..tagEnd];
            if ((requiredTagName is null
                 || name.Equals(requiredTagName, StringComparison.OrdinalIgnoreCase))
                && (requiredClass is null
                    || HasClass(openTag, requiredClass)))
            {
                openingTag = new OpeningTag(name, openTag, index, tagEnd);
                return true;
            }

            index = tagEnd;
        }

        openingTag = default;
        return false;
    }

    private static ClosingTag FindMatchingClosingTag(
        string html,
        int openingTagStart,
        string tagName)
    {
        var depth = 0;
        var index = openingTagStart;
        while ((index = html.IndexOf('<', index)) >= 0)
        {
            if (index + 1 >= html.Length)
            {
                break;
            }

            var isClosing = html[index + 1] == '/';
            var nameStart = index + (isClosing ? 2 : 1);
            if (!html.AsSpan(nameStart).StartsWith(
                    tagName,
                    StringComparison.OrdinalIgnoreCase))
            {
                index++;
                continue;
            }

            var nameEnd = nameStart + tagName.Length;
            if (nameEnd < html.Length
                && (char.IsLetterOrDigit(html[nameEnd])
                    || html[nameEnd] is '-' or ':'))
            {
                index++;
                continue;
            }

            var tagEnd = FindTagEnd(html, nameEnd);
            if (isClosing)
            {
                depth--;
                if (depth == 0)
                {
                    return new ClosingTag(index, tagEnd);
                }
            }
            else if (html[tagEnd - 2] != '/')
            {
                depth++;
            }

            index = tagEnd;
        }

        throw new InvalidDataException(
            $"Unclosed <{tagName}> element in PandaWOW news HTML.");
    }

    private static int FindTagEnd(string html, int startIndex)
    {
        var quote = '\0';
        for (var index = startIndex; index < html.Length; index++)
        {
            var character = html[index];
            if (quote != '\0')
            {
                if (character == quote)
                {
                    quote = '\0';
                }
            }
            else if (character is '"' or '\'')
            {
                quote = character;
            }
            else if (character == '>')
            {
                return index + 1;
            }
        }

        throw new InvalidDataException("Unclosed tag in PandaWOW news HTML.");
    }

    private static bool HasClass(string openingTag, string className)
    {
        var classes = GetAttribute(openingTag, "class");
        if (classes is null)
        {
            return false;
        }

        return classes.Split(
                (char[]?)null,
                StringSplitOptions.RemoveEmptyEntries
                | StringSplitOptions.TrimEntries)
            .Contains(className, StringComparer.Ordinal);
    }

    private static string? GetAttribute(string openingTag, string attributeName)
    {
        var index = 1;
        while (index < openingTag.Length)
        {
            while (index < openingTag.Length
                   && (char.IsWhiteSpace(openingTag[index])
                       || openingTag[index] is '<' or '>'))
            {
                index++;
            }

            var nameStart = index;
            while (index < openingTag.Length
                   && !char.IsWhiteSpace(openingTag[index])
                   && openingTag[index] is not '=' and not '>')
            {
                index++;
            }

            var name = openingTag[nameStart..index];
            while (index < openingTag.Length
                   && char.IsWhiteSpace(openingTag[index]))
            {
                index++;
            }

            if (index >= openingTag.Length || openingTag[index] != '=')
            {
                continue;
            }

            index++;
            while (index < openingTag.Length
                   && char.IsWhiteSpace(openingTag[index]))
            {
                index++;
            }

            if (index >= openingTag.Length)
            {
                break;
            }

            var quote = openingTag[index] is '"' or '\''
                ? openingTag[index++]
                : '\0';
            var valueStart = index;
            while (index < openingTag.Length
                   && (quote == '\0'
                       ? !char.IsWhiteSpace(openingTag[index])
                         && openingTag[index] != '>'
                       : openingTag[index] != quote))
            {
                index++;
            }

            var value = openingTag[valueStart..index];
            if (quote != '\0' && index < openingTag.Length)
            {
                index++;
            }

            if (name.Equals(attributeName, StringComparison.OrdinalIgnoreCase))
            {
                return WebUtility.HtmlDecode(value);
            }
        }

        return null;
    }

    private static string StripTags(string html)
    {
        var text = new StringBuilder(html.Length);
        var insideTag = false;
        foreach (var character in html)
        {
            if (character == '<')
            {
                insideTag = true;
            }
            else if (character == '>')
            {
                insideTag = false;
                text.Append(' ');
            }
            else if (!insideTag)
            {
                text.Append(character);
            }
        }

        return WebUtility.HtmlDecode(text.ToString());
    }

    private static string ConvertArticleHtmlToText(string html)
    {
        var output = new StringBuilder(html.Length);
        var index = 0;
        var listDepth = 0;
        while (index < html.Length)
        {
            if (html[index] != '<')
            {
                var nextTag = html.IndexOf('<', index);
                if (nextTag < 0)
                {
                    nextTag = html.Length;
                }

                AppendDecodedText(output, html[index..nextTag]);
                index = nextTag;
                continue;
            }

            var tagEnd = FindTagEnd(html, index + 1);
            var rawTag = html[(index + 1)..(tagEnd - 1)].Trim();
            var isClosing = rawTag.StartsWith('/');
            var tagNameStart = isClosing ? 1 : 0;
            var tagNameEnd = tagNameStart;
            while (tagNameEnd < rawTag.Length
                   && (char.IsLetterOrDigit(rawTag[tagNameEnd])
                       || rawTag[tagNameEnd] is '-' or ':'))
            {
                tagNameEnd++;
            }

            var tagName = rawTag[tagNameStart..tagNameEnd].ToLowerInvariant();
            switch (tagName)
            {
                case "script":
                case "style":
                    if (!isClosing)
                    {
                        var closingStart = html.IndexOf(
                            $"</{tagName}",
                            tagEnd,
                            StringComparison.OrdinalIgnoreCase);
                        index = closingStart >= 0
                            ? FindTagEnd(html, closingStart + 2 + tagName.Length)
                            : html.Length;
                        continue;
                    }
                    break;

                case "ul":
                case "ol":
                    listDepth += isClosing ? -1 : 1;
                    listDepth = Math.Max(0, listDepth);
                    AppendNewLine(output);
                    break;

                case "li":
                    if (!isClosing)
                    {
                        AppendNewLine(output);
                        output.Append(' ', Math.Max(0, listDepth - 1) * 2);
                        output.Append("• ");
                    }
                    else
                    {
                        AppendNewLine(output);
                    }
                    break;

                case "h1":
                case "h2":
                case "h3":
                case "h4":
                case "h5":
                case "h6":
                case "p":
                case "div":
                case "tr":
                    AppendNewLine(output);
                    break;

                case "br":
                    AppendNewLine(output);
                    break;

                case "hr":
                    AppendNewLine(output);
                    output.Append("────────────────────────");
                    AppendNewLine(output);
                    break;

                case "td":
                case "th":
                    if (isClosing)
                    {
                        output.Append("  ");
                    }
                    break;
            }

            index = tagEnd;
        }

        return NormalizeArticleText(output.ToString());
    }

    private static void AppendDecodedText(StringBuilder output, string value)
    {
        var decoded = WebUtility.HtmlDecode(value);
        foreach (var character in decoded)
        {
            if (character == '\u00A0')
            {
                output.Append(' ');
            }
            else if (!char.IsControl(character)
                     || character is '\r' or '\n' or '\t')
            {
                output.Append(character);
            }
        }
    }

    private static void AppendNewLine(StringBuilder output)
    {
        while (output.Length > 0
               && output[^1] is ' ' or '\t')
        {
            output.Length--;
        }

        if (output.Length > 0 && output[^1] != '\n')
        {
            output.AppendLine();
        }
    }

    private static string NormalizeArticleText(string value)
    {
        var result = new StringBuilder(value.Length);
        var blankLineCount = 0;
        foreach (var rawLine in value.Replace("\r\n", "\n").Split('\n'))
        {
            var line = NormalizeText(rawLine);
            if (line.Length == 0)
            {
                blankLineCount++;
                if (blankLineCount <= 1 && result.Length > 0)
                {
                    result.AppendLine();
                }
            }
            else
            {
                blankLineCount = 0;
                result.AppendLine(line);
            }
        }

        return result.ToString().Trim();
    }

    private static string NormalizeText(string value)
    {
        var result = new StringBuilder(value.Length);
        var previousWasWhitespace = true;
        foreach (var character in value)
        {
            if (char.IsWhiteSpace(character))
            {
                if (!previousWasWhitespace)
                {
                    result.Append(' ');
                }

                previousWasWhitespace = true;
            }
            else
            {
                result.Append(character);
                previousWasWhitespace = false;
            }
        }

        return result.ToString().Trim();
    }

    private static Uri? ResolveUrl(Uri pageUri, string? value)
    {
        return !string.IsNullOrWhiteSpace(value)
               && Uri.TryCreate(pageUri, value, out var uri)
               && uri.Scheme is "http" or "https"
            ? uri
            : null;
    }

    private readonly record struct OpeningTag(
        string Name,
        string OpenTag,
        int OpenStart,
        int OpenEnd);

    private readonly record struct ClosingTag(int Start, int End);

    private readonly record struct ElementSlice(string InnerHtml, int End);
}
