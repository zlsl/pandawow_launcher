using Microsoft.Data.Sqlite;

namespace PandaWOW.Launcher.Bridge;

public sealed class BridgeCalendarEventRepository(string databasePath)
{
    public BridgeCalendarEvent? GetFeaturedEvent(DateTimeOffset now)
    {
        if (!File.Exists(databasePath))
        {
            return null;
        }

        using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadOnly,
                Cache = SqliteCacheMode.Shared
            }.ToString());
        connection.Open();
        if (!TableExists(connection, "bridge_calendar_events"))
        {
            return null;
        }

        var nowUnix = now.ToUnixTimeSeconds();
        var futureLimit = now.AddDays(7).ToUnixTimeSeconds();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT title, description, calendar_type, event_type, texture,
                   starts_at, ends_at, captured_at
            FROM bridge_calendar_events
            WHERE ends_at >= $now
              AND starts_at <= $futureLimit
            ORDER BY
                CASE
                    WHEN starts_at <= $now AND ends_at >= $now THEN 0
                    WHEN date(starts_at, 'unixepoch', 'localtime')
                         = date($now, 'unixepoch', 'localtime') THEN 1
                    ELSE 2
                END,
                starts_at,
                ends_at;
            """;
        command.Parameters.AddWithValue("$now", nowUnix);
        command.Parameters.AddWithValue("$futureLimit", futureLimit);
        using var reader = command.ExecuteReader();

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
        {
            var item = new BridgeCalendarEvent(
                reader.GetString(0),
                reader.GetNullableString(1),
                reader.GetNullableString(2),
                reader.GetNullableString(3),
                reader.GetNullableString(4),
                DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(5)),
                DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(6)),
                reader.IsDBNull(7)
                    ? null
                    : DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(7)));
            var identity = $"{item.Title}\u001f{item.StartsAt.ToUnixTimeSeconds()}"
                           + $"\u001f{item.EndsAt.ToUnixTimeSeconds()}";
            if (seen.Add(identity))
            {
                return item;
            }
        }

        return null;
    }

    private static bool TableExists(SqliteConnection connection, string table)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name);";
        command.Parameters.AddWithValue("$name", table);
        return Convert.ToInt64(command.ExecuteScalar()) != 0;
    }
}

public sealed record BridgeCalendarEvent(
    string Title,
    string? Description,
    string? CalendarType,
    string? EventType,
    string? Texture,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    DateTimeOffset? CapturedAt);
