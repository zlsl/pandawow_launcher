using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PandaWOW.Launcher.Bridge;

internal static class LuaSavedVariableReader
{
    private static readonly Regex AssignmentPattern = new(
        @"(?m)^\s*(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*=\s*",
        RegexOptions.Compiled);
    public const string PayloadVariableName = "PandaWOWBridgePayload";
    public const string NotesVariableName = "PandaWOWBridgeNotes";
    public const string DebugVariableName = "PandaWOWBridgeDebug";
    public const string WimHistoryVariableName = "WIM3_History";

    public static string ReadPayload(string filePath) =>
        LuaTableJsonConverter.ToJson(ReadVariable(filePath, PayloadVariableName));

    public static string? TryReadNotes(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return null;
        }

        var lua = ReadAllText(filePath);
        return TryExtractVariable(lua, NotesVariableName);
    }

    public static string ReadVariable(string filePath, string variableName)
    {
        var value = TryExtractVariable(ReadAllText(filePath), variableName);
        if (value is null)
        {
            throw new InvalidDataException(
                $"SavedVariables does not contain {variableName}.");
        }

        return value;
    }

    public static string? TryReadVariableAsJson(string filePath, string variableName)
    {
        if (!File.Exists(filePath))
        {
            return null;
        }

        var value = TryExtractVariable(ReadAllText(filePath), variableName);
        return value is null ? null : LuaTableJsonConverter.ToJson(value);
    }

    private static string ReadAllText(string filePath)
    {
        using var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(
            stream,
            Encoding.UTF8,
            detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    internal static string ExtractPayload(string lua) =>
        TryExtractVariable(lua, PayloadVariableName)
        ?? throw new InvalidDataException(
            $"SavedVariables does not contain {PayloadVariableName}.");

    internal static string? TryExtractVariable(string lua, string variableName)
    {
        var match = AssignmentPattern.Match(lua);
        while (match.Success)
        {
            if (match.Groups["name"].Value.Equals(variableName, StringComparison.Ordinal))
            {
                var index = match.Index + match.Length;
                return ReadAssignmentValue(lua, ref index);
            }

            match = match.NextMatch();
        }

        return null;
    }

    private static string ReadAssignmentValue(string lua, ref int index)
    {
        SkipWhitespace(lua, ref index);
        if (index >= lua.Length)
        {
            throw new InvalidDataException("SavedVariables payload is empty.");
        }

        if (lua[index] is '"' or '\'')
        {
            return ReadQuotedString(lua, ref index);
        }

        if (lua[index] == '[')
        {
            return ReadLongString(lua, ref index);
        }

        if (lua[index] == '{')
        {
            return ReadTable(lua, ref index);
        }

        throw new InvalidDataException("Unsupported SavedVariables value format.");
    }

    private static string ReadQuotedString(string text, ref int index)
    {
        var quote = text[index++];
        var result = new StringBuilder();
        while (index < text.Length)
        {
            var character = text[index++];
            if (character == quote)
            {
                return result.ToString();
            }

            if (character != '\\')
            {
                result.Append(character);
                continue;
            }

            if (index >= text.Length)
            {
                break;
            }

            var escaped = text[index++];
            switch (escaped)
            {
                case 'a': result.Append('\a'); break;
                case 'b': result.Append('\b'); break;
                case 'f': result.Append('\f'); break;
                case 'n': result.Append('\n'); break;
                case 'r': result.Append('\r'); break;
                case 't': result.Append('\t'); break;
                case 'v': result.Append('\v'); break;
                case '\\': result.Append('\\'); break;
                case '"': result.Append('"'); break;
                case '\'': result.Append('\''); break;
                case '\r':
                    if (index < text.Length && text[index] == '\n') index++;
                    result.Append('\n');
                    break;
                case '\n':
                    result.Append('\n');
                    break;
                case 'u':
                    if (index + 4 <= text.Length)
                    {
                        var hex = text[index..(index + 4)];
                        if (hex.All(static c => c is (>= '0' and <= '9')
                            or (>= 'a' and <= 'f')
                            or (>= 'A' and <= 'F')))
                        {
                            index += 4;
                            result.Append((char)int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            break;
                        }
                    }
                    result.Append(escaped);
                    break;
                default:
                    if (escaped is >= '0' and <= '9')
                    {
                        var digits = new StringBuilder().Append(escaped);
                        for (var count = 1;
                             count < 3 && index < text.Length
                                       && char.IsAsciiDigit(text[index]);
                             count++)
                        {
                            digits.Append(text[index++]);
                        }
                        result.Append((char)int.Parse(
                            digits.ToString(),
                            CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        result.Append(escaped);
                    }
                    break;
            }
        }

        throw new InvalidDataException("Unterminated SavedVariables string.");
    }

    private static string ReadLongString(string text, ref int index)
    {
        var start = index++;
        var equalsCount = 0;
        while (index < text.Length && text[index] == '=')
        {
            equalsCount++;
            index++;
        }
        if (index >= text.Length || text[index++] != '[')
        {
            throw new InvalidDataException("Invalid Lua long string.");
        }

        var terminator = "]" + new string('=', equalsCount) + "]";
        var end = text.IndexOf(terminator, index, StringComparison.Ordinal);
        if (end < 0)
        {
            throw new InvalidDataException("Unterminated Lua long string.");
        }

        _ = start;
        return text[index..end];
    }

    private static void SkipWhitespace(string text, ref int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
    }

    private static string ReadTable(string text, ref int index)
    {
        var start = index;
        var depth = 0;
        while (index < text.Length)
        {
            var character = text[index];
            if (character is '"' or '\'')
            {
                _ = ReadQuotedString(text, ref index);
                continue;
            }
            if (character == '[' && IsLongStringStart(text, index))
            {
                _ = ReadLongString(text, ref index);
                continue;
            }
            if (character == '{')
            {
                depth++;
                index++;
                continue;
            }
            if (character == '}')
            {
                depth--;
                index++;
                if (depth == 0)
                {
                    return text[start..index];
                }
                continue;
            }
            index++;
        }

        throw new InvalidDataException("Unterminated Lua table.");
    }

    private static bool IsLongStringStart(string text, int index)
    {
        if (index >= text.Length || text[index] != '[')
        {
            return false;
        }

        index++;
        while (index < text.Length && text[index] == '=') index++;
        return index < text.Length && text[index] == '[';
    }
}
