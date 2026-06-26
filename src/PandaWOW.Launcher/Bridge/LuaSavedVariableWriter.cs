using System.Text;
using System.Text.RegularExpressions;

namespace PandaWOW.Launcher.Bridge;

internal static partial class LuaSavedVariableWriter
{
    public static void WritePayload(string filePath, string payloadJson) =>
        WriteVariable(filePath, LuaSavedVariableReader.PayloadVariableName, payloadJson);

    public static void WriteNotes(string filePath, string notesJson)
        => WriteVariable(filePath, LuaSavedVariableReader.NotesVariableName, notesJson);

    private static void WriteVariable(string filePath, string variableName, string value)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var existing = File.Exists(filePath)
            ? File.ReadAllText(filePath, Encoding.UTF8)
            : string.Empty;
        var assignment = FormatAssignment(variableName, value);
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
        var pattern = $@"\b{Regex.Escape(variableName)}\s*=\s*(?:""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'|\[(=*)\[[\s\S]*?\]\1\])";
        var match = Regex.Match(lua, pattern, RegexOptions.Singleline);
        if (match.Success)
        {
            return lua[..match.Index] + assignment + lua[(match.Index + match.Length)..];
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
}
