using System.Globalization;
using System.Text;
using System.Text.Json;

namespace PandaWOW.Launcher.Bridge;

public static class LuaTableJsonConverter
{
    public static string ToJson(string luaTable)
    {
        var parser = new Parser(luaTable);
        var value = parser.ParseValue();
        parser.SkipTrivia();
        if (!parser.IsAtEnd)
        {
            throw new InvalidDataException("Unexpected data after Lua table.");
        }

        using var stream = new MemoryStream();
        using var writer = new Utf8JsonWriter(stream);
        WriteJson(writer, value);
        writer.Flush();
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public static string FromJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        var builder = new StringBuilder();
        WriteLua(builder, document.RootElement, 0);
        return builder.ToString();
    }

    private static void WriteJson(Utf8JsonWriter writer, LuaValue value)
    {
        switch (value)
        {
            case LuaNil:
                writer.WriteNullValue();
                break;
            case LuaScalar scalar:
                WriteScalar(writer, scalar.Value);
                break;
            case LuaTable table:
                WriteTable(writer, table);
                break;
        }
    }

    private static void WriteScalar(Utf8JsonWriter writer, object value)
    {
        switch (value)
        {
            case string text:
                writer.WriteStringValue(text);
                break;
            case bool boolean:
                writer.WriteBooleanValue(boolean);
                break;
            case double number:
                writer.WriteNumberValue(number);
                break;
            default:
                writer.WriteNullValue();
                break;
        }
    }

    private static void WriteTable(Utf8JsonWriter writer, LuaTable table)
    {
        if (TryGetArrayLength(table, out var length))
        {
            writer.WriteStartArray();
            for (var index = 1; index <= length; index++)
            {
                WriteJson(writer, table.Entries.First(entry => IsNumberKey(entry.Key, index)).Value);
            }
            writer.WriteEndArray();
            return;
        }

        writer.WriteStartObject();
        foreach (var entry in table.Entries)
        {
            var name = entry.Key switch
            {
                string text => text,
                double number => number.ToString("R", CultureInfo.InvariantCulture),
                _ => null
            };
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            writer.WritePropertyName(name);
            WriteJson(writer, entry.Value);
        }
        writer.WriteEndObject();
    }

    private static bool TryGetArrayLength(LuaTable table, out int length)
    {
        length = 0;
        if (table.Entries.Count == 0)
        {
            return true;
        }

        var keys = new HashSet<int>();
        foreach (var entry in table.Entries)
        {
            if (entry.Key is not double number
                || number % 1 != 0
                || number < 1
                || number > int.MaxValue)
            {
                return false;
            }
            keys.Add((int)number);
        }

        length = keys.Count;
        for (var index = 1; index <= length; index++)
        {
            if (!keys.Contains(index))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsNumberKey(object key, int index) =>
        key is double number && Math.Abs(number - index) < double.Epsilon;

    private static void WriteLua(StringBuilder builder, JsonElement element, int depth)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                builder.AppendLine("{");
                foreach (var property in element.EnumerateObject())
                {
                    Indent(builder, depth + 1);
                    builder.Append("[\"");
                    builder.Append(EscapeLuaString(property.Name));
                    builder.Append("\"] = ");
                    WriteLua(builder, property.Value, depth + 1);
                    builder.AppendLine(",");
                }
                Indent(builder, depth);
                builder.Append('}');
                break;
            case JsonValueKind.Array:
                builder.AppendLine("{");
                foreach (var item in element.EnumerateArray())
                {
                    Indent(builder, depth + 1);
                    WriteLua(builder, item, depth + 1);
                    builder.AppendLine(",");
                }
                Indent(builder, depth);
                builder.Append('}');
                break;
            case JsonValueKind.String:
                builder.Append('"');
                builder.Append(EscapeLuaString(element.GetString() ?? string.Empty));
                builder.Append('"');
                break;
            case JsonValueKind.Number:
                builder.Append(element.GetRawText());
                break;
            case JsonValueKind.True:
                builder.Append("true");
                break;
            case JsonValueKind.False:
                builder.Append("false");
                break;
            default:
                builder.Append("nil");
                break;
        }
    }

    private static void Indent(StringBuilder builder, int depth) =>
        builder.Append(' ', depth * 2);

    private static string EscapeLuaString(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal);

    private abstract record LuaValue;
    private sealed record LuaNil : LuaValue;
    private sealed record LuaScalar(object Value) : LuaValue;
    private sealed record LuaTable(List<LuaEntry> Entries) : LuaValue;
    private sealed record LuaEntry(object Key, LuaValue Value);

    private sealed class Parser(string text)
    {
        private int _index;

        public bool IsAtEnd => _index >= text.Length;

        public LuaValue ParseValue()
        {
            SkipTrivia();
            if (IsAtEnd)
            {
                throw new InvalidDataException("Unexpected end of Lua value.");
            }

            return text[_index] switch
            {
                '{' => ParseTable(),
                '"' or '\'' => new LuaScalar(ParseQuotedString()),
                '[' when IsLongStringStart() => new LuaScalar(ParseLongString()),
                '-' or >= '0' and <= '9' => new LuaScalar(ParseNumber()),
                _ => ParseIdentifierValue()
            };
        }

        public void SkipTrivia()
        {
            while (!IsAtEnd)
            {
                if (char.IsWhiteSpace(text[_index]))
                {
                    _index++;
                    continue;
                }

                if (_index + 1 < text.Length && text[_index] == '-' && text[_index + 1] == '-')
                {
                    _index += 2;
                    while (!IsAtEnd && text[_index] is not '\r' and not '\n') _index++;
                    continue;
                }

                break;
            }
        }

        private LuaTable ParseTable()
        {
            Expect('{');
            var entries = new List<LuaEntry>();
            var implicitIndex = 1;
            while (true)
            {
                SkipTrivia();
                if (TryConsume('}'))
                {
                    return new LuaTable(entries);
                }

                object key;
                LuaValue value;
                if (TryConsume('['))
                {
                    var parsedKey = ParseValue();
                    SkipTrivia();
                    Expect(']');
                    SkipTrivia();
                    Expect('=');
                    key = KeyFromValue(parsedKey);
                    value = ParseValue();
                }
                else if (TryReadIdentifier(out var identifier))
                {
                    SkipTrivia();
                    if (TryConsume('='))
                    {
                        key = identifier;
                        value = ParseValue();
                    }
                    else
                    {
                        key = (double)implicitIndex++;
                        value = IdentifierValue(identifier);
                    }
                }
                else
                {
                    key = (double)implicitIndex++;
                    value = ParseValue();
                }

                entries.Add(new LuaEntry(key, value));
                SkipTrivia();
                _ = TryConsume(',') || TryConsume(';');
            }
        }

        private static object KeyFromValue(LuaValue value) =>
            value switch
            {
                LuaScalar { Value: string text } => text,
                LuaScalar { Value: double number } => number,
                _ => throw new InvalidDataException("Unsupported Lua table key.")
            };

        private LuaValue ParseIdentifierValue()
        {
            if (!TryReadIdentifier(out var identifier))
            {
                throw new InvalidDataException($"Unexpected Lua character: {text[_index]}.");
            }
            return IdentifierValue(identifier);
        }

        private static LuaValue IdentifierValue(string identifier) =>
            identifier switch
            {
                "true" => new LuaScalar(true),
                "false" => new LuaScalar(false),
                "nil" => new LuaNil(),
                _ => new LuaScalar(identifier)
            };

        private bool TryReadIdentifier(out string identifier)
        {
            SkipTrivia();
            identifier = string.Empty;
            if (IsAtEnd || !(char.IsLetter(text[_index]) || text[_index] == '_'))
            {
                return false;
            }

            var start = _index++;
            while (!IsAtEnd && (char.IsLetterOrDigit(text[_index]) || text[_index] == '_'))
            {
                _index++;
            }
            identifier = text[start.._index];
            return true;
        }

        private double ParseNumber()
        {
            var start = _index;
            if (!IsAtEnd && text[_index] == '-') _index++;
            while (!IsAtEnd && char.IsAsciiDigit(text[_index])) _index++;
            if (!IsAtEnd && text[_index] == '.')
            {
                _index++;
                while (!IsAtEnd && char.IsAsciiDigit(text[_index])) _index++;
            }
            if (!IsAtEnd && text[_index] is 'e' or 'E')
            {
                _index++;
                if (!IsAtEnd && text[_index] is '+' or '-') _index++;
                while (!IsAtEnd && char.IsAsciiDigit(text[_index])) _index++;
            }

            return double.Parse(text[start.._index], CultureInfo.InvariantCulture);
        }

        private string ParseQuotedString()
        {
            var quote = text[_index++];
            var builder = new StringBuilder();
            while (!IsAtEnd)
            {
                var character = text[_index++];
                if (character == quote)
                {
                    return builder.ToString();
                }
                if (character != '\\')
                {
                    builder.Append(character);
                    continue;
                }
                if (IsAtEnd) break;
                var escaped = text[_index++];
                builder.Append(escaped switch
                {
                    'a' => '\a',
                    'b' => '\b',
                    'f' => '\f',
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    'v' => '\v',
                    '\\' => '\\',
                    '"' => '"',
                    '\'' => '\'',
                    _ => escaped
                });
            }

            throw new InvalidDataException("Unterminated Lua string.");
        }

        private bool IsLongStringStart()
        {
            var probe = _index + 1;
            while (probe < text.Length && text[probe] == '=') probe++;
            return probe < text.Length && text[probe] == '[';
        }

        private string ParseLongString()
        {
            _index++;
            var equalsCount = 0;
            while (!IsAtEnd && text[_index] == '=')
            {
                equalsCount++;
                _index++;
            }
            Expect('[');
            var terminator = "]" + new string('=', equalsCount) + "]";
            var end = text.IndexOf(terminator, _index, StringComparison.Ordinal);
            if (end < 0)
            {
                throw new InvalidDataException("Unterminated Lua long string.");
            }

            var result = text[_index..end];
            _index = end + terminator.Length;
            return result;
        }

        private bool TryConsume(char expected)
        {
            SkipTrivia();
            if (IsAtEnd || text[_index] != expected)
            {
                return false;
            }
            _index++;
            return true;
        }

        private void Expect(char expected)
        {
            if (!TryConsume(expected))
            {
                throw new InvalidDataException($"Expected Lua character '{expected}'.");
            }
        }
    }
}
