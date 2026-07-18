using System.Text;
using System.Text.RegularExpressions;

namespace PandaWOW.Launcher.Bridge;

internal static partial class LuaSavedVariableWriter
{
    public static void WritePayload(string filePath, string payloadJson) =>
        WriteVariable(
            filePath,
            LuaSavedVariableReader.PayloadVariableName,
            LuaTableJsonConverter.FromJson(payloadJson),
            rawValue: true);

    public static void WriteNotes(string filePath, string notesJson)
        => WriteVariable(
            filePath,
            LuaSavedVariableReader.NotesVariableName,
            notesJson,
            rawValue: false);

    public static void WriteDebug(string filePath, bool enabled) =>
        WriteVariable(
            filePath,
            LuaSavedVariableReader.DebugVariableName,
            enabled ? "true" : "false",
            rawValue: true);

    private static void WriteVariable(
        string filePath,
        string variableName,
        string value,
        bool rawValue)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var existing = File.Exists(filePath)
            ? File.ReadAllText(filePath, Encoding.UTF8)
            : string.Empty;
        var assignment = rawValue
            ? $"{variableName} = {value}"
            : FormatAssignment(variableName, value);
        var updated = ReplaceOrAppendVariable(
            existing,
            variableName,
            assignment);

        var temporaryPath = filePath + ".tmp";
        File.WriteAllText(temporaryPath, updated, new UTF8Encoding(false));
        File.Move(temporaryPath, filePath, true);
    }

    private static string ReplaceOrAppendVariable(
        string lua,
        string variableName,
        string assignment)
    {
        if (TryFindAssignment(lua, variableName, out var start, out var end))
        {
            return lua[..start] + assignment + lua[end..];
        }

        if (string.IsNullOrWhiteSpace(lua))
        {
            return assignment + Environment.NewLine;
        }

        return lua.TrimEnd() + Environment.NewLine + Environment.NewLine + assignment + Environment.NewLine;
    }

    private static string FormatAssignment(string variableName, string value)
    {
        if (string.Equals(variableName, LuaSavedVariableReader.NotesVariableName, StringComparison.Ordinal)
            || value.Length > 512
            || value.Contains('\n', StringComparison.Ordinal))
        {
            var equals = string.Empty;
            while (value.Contains($"]{equals}]", StringComparison.Ordinal))
            {
                equals += "=";
            }

            return $"{variableName} = [{equals}[{value}]{equals}]";
        }

        return $"{variableName} = \"{EscapeQuotedString(value)}\"";
    }

    private static string EscapeQuotedString(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal);

    private static bool TryFindAssignment(
        string lua,
        string variableName,
        out int start,
        out int end)
    {
        var pattern = $@"(?m)^\s*{Regex.Escape(variableName)}\s*=\s*";
        var match = Regex.Match(lua, pattern);
        if (!match.Success)
        {
            start = 0;
            end = 0;
            return false;
        }

        start = match.Index;
        var index = match.Index + match.Length;
        SkipWhitespace(lua, ref index);
        ReadValue(lua, ref index);
        end = index;
        return true;
    }

    private static void ReadValue(string text, ref int index)
    {
        if (index >= text.Length)
        {
            return;
        }

        if (text[index] is '"' or '\'')
        {
            ReadQuotedString(text, ref index);
            return;
        }

        if (text[index] == '[' && IsLongStringStart(text, index))
        {
            ReadLongString(text, ref index);
            return;
        }

        if (text[index] == '{')
        {
            ReadTable(text, ref index);
            return;
        }

        while (index < text.Length && text[index] is not '\r' and not '\n')
        {
            index++;
        }
    }

    private static void ReadQuotedString(string text, ref int index)
    {
        var quote = text[index++];
        while (index < text.Length)
        {
            var character = text[index++];
            if (character == quote)
            {
                return;
            }
            if (character == '\\' && index < text.Length)
            {
                index++;
            }
        }
    }

    private static void ReadLongString(string text, ref int index)
    {
        index++;
        var equalsCount = 0;
        while (index < text.Length && text[index] == '=')
        {
            equalsCount++;
            index++;
        }
        if (index < text.Length && text[index] == '[') index++;
        var terminator = "]" + new string('=', equalsCount) + "]";
        var end = text.IndexOf(terminator, index, StringComparison.Ordinal);
        index = end < 0 ? text.Length : end + terminator.Length;
    }

    private static void ReadTable(string text, ref int index)
    {
        var depth = 0;
        while (index < text.Length)
        {
            var character = text[index];
            if (character is '"' or '\'')
            {
                ReadQuotedString(text, ref index);
                continue;
            }
            if (character == '[' && IsLongStringStart(text, index))
            {
                ReadLongString(text, ref index);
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
                    return;
                }
                continue;
            }
            index++;
        }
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

    private static void SkipWhitespace(string text, ref int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
    }
}
