using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace PandaWOW.Launcher.Bridge;

public sealed class BridgeCharacterRepository(string databasePath)
{
    private const string WimWorldHistoryOwnerName = "__wim_world__";

    public bool HasCharacters()
    {
        if (!File.Exists(databasePath)) return false;
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT EXISTS(
                SELECT 1 FROM bridge_characters
                WHERE name COLLATE NOCASE <> $wimWorldHistoryOwnerName
                LIMIT 1);
            """;
        command.Parameters.AddWithValue("$wimWorldHistoryOwnerName", WimWorldHistoryOwnerName);
        return Convert.ToInt64(command.ExecuteScalar()) != 0;
    }

    public IReadOnlyList<BridgeAccountSummary> GetAccounts()
    {
        if (!File.Exists(databasePath)) return [];
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT a.id, a.account_key, COUNT(c.id)
            FROM bridge_accounts a
            JOIN bridge_characters c ON c.account_id = a.id
             AND c.name COLLATE NOCASE <> $wimWorldHistoryOwnerName
            GROUP BY a.id, a.account_key
            ORDER BY a.account_key COLLATE NOCASE;
            """;
        command.Parameters.AddWithValue("$wimWorldHistoryOwnerName", WimWorldHistoryOwnerName);
        using var reader = command.ExecuteReader();
        var result = new List<BridgeAccountSummary>();
        while (reader.Read())
        {
            result.Add(new BridgeAccountSummary(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetInt32(2)));
        }
        return result;
    }

    public IReadOnlyList<BridgeCharacterSummary> GetCharacters(long accountId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT id, name, realm, class_name, class_token, level, guild_name,
                   guild_rank_name, specialization_name, money, captured_at,
                   total_time_played
            FROM bridge_characters
            WHERE account_id = $accountId
              AND name COLLATE NOCASE <> $wimWorldHistoryOwnerName
            ORDER BY level DESC, name COLLATE NOCASE;
            """;
        command.Parameters.AddWithValue("$accountId", accountId);
        command.Parameters.AddWithValue("$wimWorldHistoryOwnerName", WimWorldHistoryOwnerName);
        using var reader = command.ExecuteReader();
        var result = new List<BridgeCharacterSummary>();
        while (reader.Read())
        {
            result.Add(new BridgeCharacterSummary(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetNullableString(3),
                reader.GetNullableString(4),
                reader.GetNullableInt32(5),
                reader.GetNullableString(6),
                reader.GetNullableString(7),
                reader.GetNullableString(8),
                reader.GetNullableInt64(9),
                reader.GetNullableInt64(10),
                reader.GetNullableInt64(11)));
        }
        return result;
    }

    public BridgeCharacterDetail GetCharacter(long characterId)
    {
        using var connection = Open();
        var (character, payloadJson) = ReadCharacter(connection, characterId);
        var extensions = ParseCharacterExtensions(payloadJson);
        var equipment = ReadItems(connection, characterId, "equipment");
        var inventory = ReadItems(connection, characterId, "inventory");
        var bank = ReadItems(connection, characterId, "bank");
        var textureFallback = BuildTextureFallback(equipment, inventory, bank);
        var missingItemIds = equipment.Concat(inventory).Concat(bank)
            .Where(item => string.IsNullOrWhiteSpace(item.TextureName) && item.ItemId is > 0)
            .Select(item => item.ItemId!.Value)
            .Distinct()
            .ToArray();
        if (missingItemIds.Length > 0)
        {
            foreach (var (itemId, texture) in ResolveItemTextures(missingItemIds))
            {
                textureFallback.TryAdd(itemId, texture);
            }
        }

        return character with
        {
            Equipment = ApplyTextureFallback(equipment, textureFallback),
            Inventory = ApplyTextureFallback(inventory, textureFallback),
            Bank = ApplyTextureFallback(bank, textureFallback),
            Talents = ReadTalents(connection, characterId),
            Glyphs = ReadGlyphs(connection, characterId),
            Quests = ReadQuests(connection, characterId),
            Friends = ReadSocial(connection, characterId, "friend"),
            Ignores = ReadSocial(connection, characterId, "ignore"),
            Stats = extensions.Stats,
            Currencies = extensions.Currencies,
            Reputations = extensions.Reputations,
            Location = extensions.Location,
            Kills = ReadPvpEvents(connection, characterId, "kill"),
            Attackers = ReadPvpEvents(connection, characterId, "attacked"),
            Deaths = ReadPvpEvents(connection, characterId, "death"),
            WorldMessages = [],
            WhisperConversations = ReadWhisperConversations(connection, characterId),
            ChatSessions = ReadChatSessions(connection, characterId)
        };
    }

    public IReadOnlyList<BridgeChatMessageRecord> GetCommonChatMessages(
        long characterId,
        int offset,
        int limit)
    {
        using var connection = Open();
        return ReadCommonChatMessages(connection, characterId, offset, limit);
    }

    public IReadOnlyList<BridgeChatMessageRecord> GetWhisperMessages(
        long characterId,
        string participant,
        int offset,
        int limit)
    {
        using var connection = Open();
        return ReadChatMessages(
            connection,
            characterId,
            "whisper",
            participant: participant,
            offset: offset,
            limit: limit);
    }

    public IReadOnlyList<BridgeChatMessageRecord> GetChatSessionMessages(
        long characterId,
        BridgeChatSessionRecord session,
        int offset,
        int limit)
    {
        using var connection = Open();
        return ReadChatMessages(
            connection,
            characterId,
            session.Kind,
            sessionId: session.SessionId,
            offset: offset,
            limit: limit);
    }

    public IReadOnlyList<BridgeChatSearchResultRecord> SearchChatMessages(
        long characterId,
        string? query,
        string? sender,
        long? from,
        long? to,
        bool includeWorld,
        bool includeWhisper,
        bool includeGuild,
        bool includeRaid,
        int limit)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            WITH owner AS (
                SELECT account_id, realm
                FROM bridge_characters
                WHERE id = $characterId
            )
            SELECT m.event_id, m.kind, m.occurred_at, m.sender, m.message,
                   m.channel_name, m.session_id, c.name, c.realm
            FROM bridge_chat_messages m
            JOIN bridge_characters c ON c.id = m.character_id
            JOIN owner o ON o.account_id = c.account_id
                        AND o.realm = c.realm COLLATE NOCASE
            WHERE ($from IS NULL OR m.occurred_at >= $from)
              AND ($to IS NULL OR m.occurred_at <= $to)
              AND (
                    ($includeWorld = 1 AND m.kind IN ('world', 'say', 'yell'))
                 OR ($includeWhisper = 1 AND m.kind = 'whisper')
                 OR ($includeGuild = 1 AND m.kind IN ('guild', 'officer'))
                 OR ($includeRaid = 1 AND m.kind IN ('party', 'raid', 'instance'))
              )
            ORDER BY m.occurred_at DESC, m.id DESC
            LIMIT $candidateLimit;
            """;
        command.Parameters.AddWithValue("$characterId", characterId);
        command.AddNullable("$from", from);
        command.AddNullable("$to", to);
        command.Parameters.AddWithValue("$includeWorld", includeWorld ? 1 : 0);
        command.Parameters.AddWithValue("$includeWhisper", includeWhisper ? 1 : 0);
        command.Parameters.AddWithValue("$includeGuild", includeGuild ? 1 : 0);
        command.Parameters.AddWithValue("$includeRaid", includeRaid ? 1 : 0);
        var resultLimit = Math.Clamp(limit, 1, 500);
        command.Parameters.AddWithValue("$candidateLimit", Math.Clamp(resultLimit * 20, 500, 5000));

        using var reader = command.ExecuteReader();
        var rows = new List<(
            string EventId,
            string Kind,
            long OccurredAt,
            string? Sender,
            string Message,
            string? ChannelName,
            string? SessionId,
            string OwnerCharacter,
            string Realm)>();
        while (reader.Read())
        {
            rows.Add((
                reader.GetString(0),
                reader.GetString(1),
                reader.GetInt64(2),
                reader.GetNullableString(3),
                reader.GetString(4),
                reader.GetNullableString(5),
                reader.GetNullableString(6),
                reader.GetString(7),
                reader.GetString(8)));
        }
        reader.Close();

        var queryText = string.IsNullOrWhiteSpace(query) ? null : query.Trim();
        var senderText = string.IsNullOrWhiteSpace(sender) ? null : sender.Trim();
        var classTokenCache = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        return rows
            .Where(row => queryText is null
                          || row.Message.Contains(queryText, StringComparison.OrdinalIgnoreCase)
                          || (row.Sender?.Contains(queryText, StringComparison.OrdinalIgnoreCase) ?? false))
            .Where(row => senderText is null
                          || (row.Sender?.Contains(senderText, StringComparison.OrdinalIgnoreCase) ?? false))
            .Take(resultLimit)
            .Select(row => new BridgeChatSearchResultRecord(
                new BridgeChatMessageRecord(
                    row.EventId,
                    row.Kind,
                    row.OccurredAt,
                    row.Sender,
                    ResolveSenderClassToken(connection, characterId, row.Sender, classTokenCache),
                    row.Message,
                    row.ChannelName,
                    row.SessionId),
                row.OwnerCharacter,
                row.Realm))
            .ToArray();
    }

    public IReadOnlyList<BridgeWorldAuthorRecord> GetWorldAuthors(long characterId, int limit)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            WITH owner AS (
                SELECT account_id, realm
                FROM bridge_characters
                WHERE id = $characterId
            ),
            scoped AS (
                SELECT
                    CASE
                        WHEN instr(COALESCE(m.sender, ''), '-') > 0
                        THEN substr(m.sender, 1, instr(m.sender, '-') - 1)
                        ELSE COALESCE(NULLIF(m.sender, ''), '?')
                    END sender_name,
                    m.occurred_at,
                    m.message
                FROM bridge_chat_messages m
                JOIN bridge_characters c ON c.id = m.character_id
                JOIN owner o ON o.account_id = c.account_id
                            AND o.realm = c.realm COLLATE NOCASE
                WHERE m.kind = 'world'
                  AND m.sender IS NOT NULL
                  AND trim(m.sender) <> ''
            ),
            grouped AS (
                SELECT sender_name, COUNT(*) message_count, MAX(occurred_at) last_at
                FROM scoped
                GROUP BY sender_name
            )
            SELECT g.sender_name,
                   g.message_count,
                   g.last_at,
                   (
                       SELECT s.message
                       FROM scoped s
                       WHERE s.sender_name = g.sender_name
                       ORDER BY s.occurred_at DESC
                       LIMIT 1
                   ) last_message,
                   (
                       SELECT c.class_name
                       FROM bridge_characters c
                       JOIN owner o ON o.account_id = c.account_id
                       WHERE c.name = g.sender_name COLLATE NOCASE
                         AND c.realm = o.realm COLLATE NOCASE
                         AND c.class_name IS NOT NULL
                       LIMIT 1
                   ) class_name,
                   (
                       SELECT c.class_token
                       FROM bridge_characters c
                       JOIN owner o ON o.account_id = c.account_id
                       WHERE c.name = g.sender_name COLLATE NOCASE
                         AND c.realm = o.realm COLLATE NOCASE
                         AND c.class_token IS NOT NULL
                       LIMIT 1
                   ) class_token,
                   (
                       SELECT c.guild_name
                       FROM bridge_characters c
                       JOIN owner o ON o.account_id = c.account_id
                       WHERE c.name = g.sender_name COLLATE NOCASE
                         AND c.realm = o.realm COLLATE NOCASE
                         AND c.guild_name IS NOT NULL
                       LIMIT 1
                   ) guild_name
            FROM grouped g
            ORDER BY g.message_count DESC, g.last_at DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$characterId", characterId);
        command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 500));

        using var reader = command.ExecuteReader();
        var rows = new List<BridgeWorldAuthorRecord>();
        while (reader.Read())
        {
            rows.Add(new BridgeWorldAuthorRecord(
                reader.GetString(0),
                reader.GetInt32(1),
                reader.GetInt64(2),
                reader.GetNullableString(3),
                reader.GetNullableString(4),
                reader.GetNullableString(5),
                reader.GetNullableString(6)));
        }
        return rows;
    }

    private static IReadOnlyList<BridgePvpEventRecord> ReadPvpEvents(
        SqliteConnection connection,
        long characterId,
        string kind)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT event_id, kind, occurred_at, opponent_guid, opponent_name,
                   opponent_class_name, opponent_class_token, opponent_race_name,
                   opponent_sex, zone_text, sub_zone_text, map_name, map_area_id,
                   position_x, position_y, instance_name, instance_type
            FROM bridge_pvp_events
            WHERE character_id = $characterId AND kind = $kind
            ORDER BY occurred_at DESC, id DESC;
            """;
        command.Parameters.AddWithValue("$characterId", characterId);
        command.Parameters.AddWithValue("$kind", kind);
        using var reader = command.ExecuteReader();
        var result = new List<BridgePvpEventRecord>();
        while (reader.Read())
        {
            result.Add(new BridgePvpEventRecord(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetInt64(2),
                reader.GetNullableString(3),
                reader.GetNullableString(4),
                reader.GetNullableString(5),
                reader.GetNullableString(6),
                reader.GetNullableString(7),
                reader.GetNullableInt32(8),
                reader.GetNullableString(9),
                reader.GetNullableString(10),
                reader.GetNullableString(11),
                reader.GetNullableInt32(12),
                reader.IsDBNull(13) ? null : reader.GetDouble(13),
                reader.IsDBNull(14) ? null : reader.GetDouble(14),
                reader.GetNullableString(15),
                reader.GetNullableString(16)));
        }
        return result;
    }

    private static IReadOnlyList<BridgeChatMessageRecord> ReadChatMessages(
        SqliteConnection connection,
        long characterId,
        string kind,
        string? sessionId = null,
        string? participant = null,
        int offset = 0,
        int limit = 0)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT event_id, kind, occurred_at, sender, message, channel_name, session_id
            FROM bridge_chat_messages
            WHERE character_id = $characterId
              AND kind = $kind
              AND ($sessionId IS NULL OR session_id = $sessionId)
              AND ($participant IS NULL
                   OR COALESCE(NULLIF(channel_name, ''), NULLIF(sender, ''), 'Unknown') = $participant COLLATE NOCASE)
            ORDER BY occurred_at DESC, id DESC
            LIMIT $limit OFFSET $offset;
            """;
        command.Parameters.AddWithValue("$characterId", characterId);
        command.Parameters.AddWithValue("$kind", kind);
        command.AddNullable("$sessionId", sessionId);
        command.AddNullable("$participant", participant);
        command.Parameters.AddWithValue("$limit", limit <= 0 ? 50 : limit);
        command.Parameters.AddWithValue("$offset", Math.Max(0, offset));
        using var reader = command.ExecuteReader();
        var rows = new List<(
            string EventId,
            string Kind,
            long OccurredAt,
            string? Sender,
            string Message,
            string? ChannelName,
            string? SessionId)>();
        while (reader.Read())
        {
            rows.Add((
                reader.GetString(0),
                reader.GetString(1),
                reader.GetInt64(2),
                reader.GetNullableString(3),
                reader.GetString(4),
                reader.GetNullableString(5),
                reader.GetNullableString(6)));
        }
        reader.Close();

        var classTokenCache = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        rows.Reverse();
        return rows
            .Select(row => new BridgeChatMessageRecord(
                row.EventId,
                row.Kind,
                row.OccurredAt,
                row.Sender,
                ResolveSenderClassToken(connection, characterId, row.Sender, classTokenCache),
                row.Message,
                row.ChannelName,
                row.SessionId))
            .ToArray();
    }

    private static IReadOnlyList<BridgeChatMessageRecord> ReadCommonChatMessages(
        SqliteConnection connection,
        long characterId,
        int offset,
        int limit)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            WITH owner AS (
                SELECT account_id, realm, guild_name
                FROM bridge_characters
                WHERE id = $characterId
            )
            SELECT * FROM (
                SELECT m.event_id, m.kind, m.occurred_at, m.sender, m.message,
                       m.channel_name, m.session_id, m.id
                FROM bridge_chat_messages m
                JOIN bridge_characters c ON c.id = m.character_id
                JOIN owner o ON o.account_id = c.account_id
                            AND o.realm = c.realm COLLATE NOCASE
                WHERE m.kind IN ('world', 'say', 'yell')
                UNION ALL
                SELECT m.event_id, m.kind, m.occurred_at, m.sender, m.message,
                       m.channel_name, m.session_id, m.id
                FROM bridge_chat_messages m
                JOIN bridge_characters c ON c.id = m.character_id
                JOIN owner o ON o.account_id = c.account_id
                            AND o.realm = c.realm COLLATE NOCASE
                WHERE m.kind IN ('guild', 'officer')
                  AND o.guild_name IS NOT NULL
                  AND (
                      m.channel_name = o.guild_name COLLATE NOCASE
                      OR c.guild_name = o.guild_name COLLATE NOCASE
                  )
            )
            ORDER BY occurred_at DESC, id DESC
            LIMIT $limit OFFSET $offset;
            """;
        command.Parameters.AddWithValue("$characterId", characterId);
        command.Parameters.AddWithValue("$limit", limit <= 0 ? 50 : limit);
        command.Parameters.AddWithValue("$offset", Math.Max(0, offset));
        using var reader = command.ExecuteReader();
        var rows = new List<(
            string EventId,
            string Kind,
            long OccurredAt,
            string? Sender,
            string Message,
            string? ChannelName,
            string? SessionId)>();
        while (reader.Read())
        {
            rows.Add((
                reader.GetString(0),
                reader.GetString(1),
                reader.GetInt64(2),
                reader.GetNullableString(3),
                reader.GetString(4),
                reader.GetNullableString(5),
                reader.GetNullableString(6)));
        }
        reader.Close();

        var classTokenCache = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        rows.Reverse();
        return rows
            .Select(row => new BridgeChatMessageRecord(
                row.EventId,
                row.Kind,
                row.OccurredAt,
                row.Sender,
                ResolveSenderClassToken(connection, characterId, row.Sender, classTokenCache),
                row.Message,
                row.ChannelName,
                row.SessionId))
            .ToArray();
    }

    private static string? ResolveSenderClassToken(
        SqliteConnection connection,
        long characterId,
        string? sender,
        Dictionary<string, string?> cache)
    {
        var name = NormalizeChatSenderName(sender);
        if (string.IsNullOrWhiteSpace(name)) return null;
        if (cache.TryGetValue(name, out var cached)) return cached;

        using var command = connection.CreateCommand();
        command.CommandText =
            """
            WITH owner AS (
                SELECT account_id, realm
                FROM bridge_characters
                WHERE id = $characterId
            )
            SELECT class_token FROM (
                SELECT c.class_token, 0 sort_order
                FROM bridge_characters c
                JOIN owner o ON o.account_id = c.account_id
                WHERE c.name = $name COLLATE NOCASE
                  AND c.realm = o.realm COLLATE NOCASE
                  AND c.class_token IS NOT NULL
                UNION ALL
                SELECT m.class_token, 1 sort_order
                FROM bridge_guild_members m
                JOIN bridge_guilds g ON g.id = m.guild_id
                JOIN owner o ON o.realm = g.realm COLLATE NOCASE
                WHERE m.name = $name COLLATE NOCASE
                  AND m.class_token IS NOT NULL
                UNION ALL
                SELECT s.class_token, 2 sort_order
                FROM bridge_seen_characters s
                JOIN owner o ON o.realm = s.realm COLLATE NOCASE
                WHERE s.name = $name COLLATE NOCASE
                  AND s.class_token IS NOT NULL
            )
            ORDER BY sort_order
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$characterId", characterId);
        command.Parameters.AddWithValue("$name", name);
        var result = command.ExecuteScalar() as string;
        cache[name] = result;
        return result;
    }

    private static string? NormalizeChatSenderName(string? sender)
    {
        if (string.IsNullOrWhiteSpace(sender)) return null;
        var value = sender.Trim();
        var realmSeparator = value.IndexOf('-');
        return realmSeparator > 0 ? value[..realmSeparator] : value;
    }

    private static IReadOnlyList<BridgeWhisperConversationRecord> ReadWhisperConversations(
        SqliteConnection connection,
        long characterId)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT COALESCE(NULLIF(channel_name, ''), NULLIF(sender, ''), 'Unknown') participant,
                   COUNT(*) count,
                   MAX(occurred_at) last_at
            FROM bridge_chat_messages
            WHERE character_id = $characterId AND kind = 'whisper'
            GROUP BY COALESCE(NULLIF(channel_name, ''), NULLIF(sender, ''), 'Unknown')
            ORDER BY last_at DESC;
            """;
        command.Parameters.AddWithValue("$characterId", characterId);
        using var reader = command.ExecuteReader();
        var rows = new List<(string Participant, int Count, long LastAt)>();
        while (reader.Read())
        {
            rows.Add((reader.GetString(0), reader.GetInt32(1), reader.GetInt64(2)));
        }
        reader.Close();

        return rows
            .Select(row => new BridgeWhisperConversationRecord(
                row.Participant,
                row.Count,
                row.LastAt,
                []))
            .ToArray();
    }

    private static IReadOnlyList<BridgeChatSessionRecord> ReadChatSessions(
        SqliteConnection connection,
        long characterId)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT s.session_id, s.kind, s.name, s.started_at, s.instance_name,
                   s.instance_type, s.difficulty_name, s.group_size,
                   COUNT(m.id), COALESCE(MAX(m.occurred_at), s.started_at)
            FROM bridge_chat_sessions s
            LEFT JOIN bridge_chat_messages m
              ON m.character_id = s.character_id AND m.session_id = s.session_id
            WHERE s.character_id = $characterId
            GROUP BY s.session_id, s.kind, s.name, s.started_at, s.instance_name,
                     s.instance_type, s.difficulty_name, s.group_size
            ORDER BY s.started_at DESC, s.id DESC;
            """;
        command.Parameters.AddWithValue("$characterId", characterId);
        using var reader = command.ExecuteReader();
        var rows = new List<BridgeChatSessionRecord>();
        while (reader.Read())
        {
            var sessionId = reader.GetString(0);
            var kind = reader.GetString(1);
            rows.Add(
                new BridgeChatSessionRecord(
                    sessionId,
                    kind,
                    reader.GetString(2),
                    reader.GetInt64(3),
                    reader.GetNullableString(4),
                    reader.GetNullableString(5),
                    reader.GetNullableString(6),
                    reader.GetNullableInt32(7),
                    reader.GetInt32(8),
                    reader.GetInt64(9)));
        }
        return rows;
    }

    public BridgeGuildDetail? GetGuild(string realm, string name)
    {
        if (!File.Exists(databasePath)) return null;
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT id, realm, name, motd, info, total_members, online_members,
                   captured_at, bank_money, bank_captured_at
            FROM bridge_guilds
            WHERE realm = $realm COLLATE NOCASE AND name = $name COLLATE NOCASE;
            """;
        command.Parameters.AddWithValue("$realm", realm);
        command.Parameters.AddWithValue("$name", name);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        var guild = new BridgeGuildDetail(
            reader.GetInt64(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetNullableString(3),
            reader.GetNullableString(4),
            reader.GetNullableInt32(5),
            reader.GetNullableInt32(6),
            reader.GetNullableInt64(7),
            reader.GetNullableInt64(8),
            reader.GetNullableInt64(9));
        reader.Close();

        var ownCharacters = ReadOwnCharacterMarkers(connection, realm, name);
        return guild with
        {
            Ranks = ReadGuildRanks(connection, guild.Id),
            Members = ReadGuildMembers(connection, guild.Id, ownCharacters),
            BankTabs = ReadGuildBankTabs(connection, guild.Id),
            Events = ReadGuildEvents(connection, guild.Id),
            BankEvents = ReadGuildBankEvents(connection, guild.Id)
        };
    }

    public IReadOnlyDictionary<int, string> ResolveItemTextures(
        IReadOnlyCollection<int> itemIds)
    {
        if (!File.Exists(databasePath) || itemIds.Count == 0)
        {
            return new Dictionary<int, string>();
        }

        var ids = itemIds.Where(id => id > 0).Distinct().ToArray();
        if (ids.Length == 0) return new Dictionary<int, string>();

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            $"""
            SELECT item_id, payload_json
            FROM bridge_items
            WHERE item_id IN ({string.Join(',', ids)}) AND item_id IS NOT NULL
            UNION ALL
            SELECT item_id, payload_json
            FROM bridge_guild_bank_items
            WHERE item_id IN ({string.Join(',', ids)}) AND item_id IS NOT NULL;
            """;
        using var reader = command.ExecuteReader();
        var result = new Dictionary<int, string>();
        while (reader.Read())
        {
            if (reader.IsDBNull(0)) continue;
            var itemId = reader.GetInt32(0);
            if (result.ContainsKey(itemId)) continue;
            var texture = GetTextureName(reader.GetString(1));
            if (!string.IsNullOrWhiteSpace(texture))
            {
                result[itemId] = texture;
            }
        }

        return result;
    }

    public IReadOnlyList<BridgeSearchSuggestion> GetSearchSuggestions(
        string query,
        int limit = 12)
    {
        if (!File.Exists(databasePath) || string.IsNullOrWhiteSpace(query)) return [];
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT kind, value, detail, ref_id, realm, guild_name, icon_value FROM (
                SELECT 'item' kind, i.name value,
                       CASE i.storage
                           WHEN 'inventory' THEN 'Предмет · инвентарь ' || c.name
                           WHEN 'bank' THEN 'Предмет · банк ' || c.name
                           ELSE 'Предмет · экипировка ' || c.name
                       END detail,
                       NULL ref_id, c.realm, c.guild_name,
                       i.payload_json icon_value
                FROM bridge_items i
                JOIN bridge_characters c ON c.id=i.character_id
                WHERE unicode_fold(i.name) LIKE $query ESCAPE '\'
                UNION
                SELECT 'item', i.name,
                       'Предмет · банк гильдии <' || g.name || '> · ' || COALESCE(t.name, 'сейф'),
                       NULL, g.realm, g.name, i.payload_json
                FROM bridge_guild_bank_items i
                JOIN bridge_guild_bank_tabs t ON t.id=i.tab_id
                JOIN bridge_guilds g ON g.id=t.guild_id
                WHERE unicode_fold(i.name) LIKE $query ESCAPE '\'
                UNION
                SELECT 'character', name,
                       'Ваш персонаж · ' || realm || ' · ур. ' || COALESCE(level, 0)
                       || ' · ' || COALESCE(class_name, 'класс неизвестен'),
                       id, realm, guild_name, class_token
                FROM bridge_characters WHERE unicode_fold(name) LIKE $query ESCAPE '\'
                UNION
                SELECT 'guild-member', m.name,
                       'Согильдиец · <' || g.name || '> · ур. ' || COALESCE(m.level, 0)
                       || ' · ' || COALESCE(m.class_name, 'класс неизвестен'),
                       m.id, g.realm, g.name, m.class_token
                FROM bridge_guild_members m
                JOIN bridge_guilds g ON g.id=m.guild_id
                WHERE unicode_fold(m.name) LIKE $query ESCAPE '\'
            )
            WHERE value IS NOT NULL
            ORDER BY CASE WHEN unicode_fold(value) LIKE $prefix ESCAPE '\' THEN 0 ELSE 1 END,
                     value COLLATE UNICODE_NOCASE
            LIMIT $limit;
            """;
        var escaped = EscapeLike(Fold(query.Trim()));
        command.Parameters.AddWithValue("$query", $"%{escaped}%");
        command.Parameters.AddWithValue("$prefix", $"{escaped}%");
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        var result = new List<BridgeSearchSuggestion>();
        while (reader.Read())
        {
            var kind = reader.GetString(0);
            var iconValue = reader.GetNullableString(6);
            result.Add(new BridgeSearchSuggestion(
                kind,
                reader.GetString(1),
                reader.GetNullableString(2),
                reader.GetNullableInt64(3),
                reader.GetNullableString(4),
                reader.GetNullableString(5),
                kind == "item"
                    ? GetTextureName(iconValue ?? string.Empty)
                    : string.IsNullOrWhiteSpace(iconValue)
                        ? null
                        : $"classicon_{iconValue.ToLowerInvariant()}"));
        }
        return result;
    }

    public BridgeSearchResult Search(string query)
    {
        if (!File.Exists(databasePath) || string.IsNullOrWhiteSpace(query))
            return new BridgeSearchResult(query, [], []);
        using var connection = Open();
        var escaped = EscapeLike(Fold(query.Trim()));
        var characters = ReadSearchCharacters(connection, escaped);
        var items = ReadSearchItems(connection, escaped);
        return new BridgeSearchResult(query.Trim(), characters, items);
    }

    private static IReadOnlyList<BridgeSearchCharacter> ReadSearchCharacters(
        SqliteConnection connection,
        string escapedQuery)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT kind, id, name, realm, guild_name, class_name, level FROM (
                SELECT 'player' kind, id, name, realm, guild_name, class_name, level
                FROM bridge_characters WHERE unicode_fold(name) LIKE $query ESCAPE '\'
                UNION ALL
                SELECT 'guild', m.id, m.name, g.realm, g.name, m.class_name, m.level
                FROM bridge_guild_members m
                JOIN bridge_guilds g ON g.id=m.guild_id
                WHERE unicode_fold(m.name) LIKE $query ESCAPE '\'
            )
            ORDER BY name COLLATE UNICODE_NOCASE;
            """;
        command.Parameters.AddWithValue("$query", $"%{escapedQuery}%");
        using var reader = command.ExecuteReader();
        var result = new List<BridgeSearchCharacter>();
        while (reader.Read())
        {
            result.Add(new BridgeSearchCharacter(
                reader.GetString(0),
                reader.GetInt64(1),
                reader.GetString(2),
                reader.GetNullableString(3),
                reader.GetNullableString(4),
                reader.GetNullableString(5),
                reader.GetNullableInt32(6)));
        }
        return result;
    }

    private static IReadOnlyList<BridgeSearchItem> ReadSearchItems(
        SqliteConnection connection,
        string escapedQuery)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT name, item_id, quantity, quality, payload_json,
                   location_kind, owner_name, realm, guild_name, tab_name,
                   bag, slot
            FROM (
                SELECT i.name, i.item_id, i.quantity, i.quality, i.payload_json,
                       i.storage location_kind, c.name owner_name, c.realm,
                       c.guild_name, NULL tab_name, i.bag, i.slot
                FROM bridge_items i
                JOIN bridge_characters c ON c.id=i.character_id
                WHERE unicode_fold(i.name) LIKE $query ESCAPE '\'
                UNION ALL
                SELECT i.name, i.item_id, i.quantity, i.quality, i.payload_json,
                       'guild-bank', NULL, g.realm, g.name, t.name, NULL, i.slot
                FROM bridge_guild_bank_items i
                JOIN bridge_guild_bank_tabs t ON t.id=i.tab_id
                JOIN bridge_guilds g ON g.id=t.guild_id
                WHERE unicode_fold(i.name) LIKE $query ESCAPE '\'
            )
            ORDER BY name COLLATE UNICODE_NOCASE, guild_name, owner_name, tab_name, slot;
            """;
        command.Parameters.AddWithValue("$query", $"%{escapedQuery}%");
        using var reader = command.ExecuteReader();
        var result = new List<BridgeSearchItem>();
        while (reader.Read())
        {
            var payload = reader.GetString(4);
            result.Add(new BridgeSearchItem(
                reader.GetNullableString(0) ?? $"Предмет #{reader.GetNullableInt32(1)}",
                reader.GetNullableInt32(1),
                reader.GetNullableInt32(2) ?? 1,
                reader.GetNullableInt32(3),
                GetTextureName(payload),
                reader.GetString(5),
                reader.GetNullableString(6),
                reader.GetNullableString(7),
                reader.GetNullableString(8),
                reader.GetNullableString(9),
                reader.GetNullableInt32(10),
                reader.GetNullableInt32(11)));
        }
        return result;
    }

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static string Fold(string value) => value.ToUpperInvariant();

    private static OwnCharacterMarkers ReadOwnCharacterMarkers(
        SqliteConnection connection,
        string realm,
        string guildName)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT name, guid FROM bridge_characters
            WHERE realm = $realm COLLATE NOCASE
              AND guild_name = $guildName COLLATE NOCASE;
            """;
        command.Parameters.AddWithValue("$realm", realm);
        command.Parameters.AddWithValue("$guildName", guildName);
        using var reader = command.ExecuteReader();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var guids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
            var guid = reader.GetNullableString(1);
            if (!string.IsNullOrWhiteSpace(guid))
            {
                guids.Add(guid);
            }
        }
        return new OwnCharacterMarkers(names, guids);
    }

    private sealed record OwnCharacterMarkers(
        HashSet<string> Names,
        HashSet<string> Guids);

    private static IReadOnlyList<BridgeGuildRankRecord> ReadGuildRanks(
        SqliteConnection connection,
        long guildId)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT rank_index, name
            FROM bridge_guild_ranks
            WHERE guild_id = $guildId
            ORDER BY rank_index;
            """;
        command.Parameters.AddWithValue("$guildId", guildId);
        using var reader = command.ExecuteReader();
        var result = new List<BridgeGuildRankRecord>();
        while (reader.Read())
        {
            result.Add(new BridgeGuildRankRecord(
                reader.GetInt32(0),
                reader.GetNullableString(1)));
        }
        return result;
    }

    private static IReadOnlyList<BridgeGuildMemberRecord> ReadGuildMembers(
        SqliteConnection connection,
        long guildId,
        OwnCharacterMarkers ownCharacters)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT id, name, guid, rank_name, rank_index, level, class_name,
                   class_token, zone, note, officer_note, online, status,
                   achievement_points, achievement_rank, reputation_standing,
                   years_offline, months_offline, days_offline, hours_offline
            FROM bridge_guild_members
            WHERE guild_id = $guildId
            ORDER BY online DESC, rank_index, name COLLATE NOCASE;
            """;
        command.Parameters.AddWithValue("$guildId", guildId);
        using var reader = command.ExecuteReader();
        var result = new List<BridgeGuildMemberRecord>();
        while (reader.Read())
        {
            var fullName = reader.GetNullableString(1);
            var memberGuid = reader.GetNullableString(2);
            var shortName = fullName?.Split('-', 2)[0];
            var isOwnCharacter = (shortName is not null && ownCharacters.Names.Contains(shortName))
                || (memberGuid is not null && ownCharacters.Guids.Contains(memberGuid));
            result.Add(new BridgeGuildMemberRecord(
                reader.GetInt64(0),
                fullName,
                memberGuid,
                reader.GetNullableString(3),
                reader.GetNullableInt32(4),
                reader.GetNullableInt32(5),
                reader.GetNullableString(6),
                reader.GetNullableString(7),
                reader.GetNullableString(8),
                reader.GetNullableString(9),
                reader.GetNullableString(10),
                reader.GetInt64(11) != 0,
                reader.GetNullableString(12),
                reader.GetNullableInt32(13),
                reader.GetNullableInt32(14),
                reader.GetNullableInt32(15),
                reader.GetNullableInt32(16),
                reader.GetNullableInt32(17),
                reader.GetNullableInt32(18),
                reader.GetNullableInt32(19),
                isOwnCharacter,
                []));
        }
        reader.Close();
        return result.Select(member => member with
        {
            Professions = ReadGuildProfessions(connection, member.Id)
        }).ToArray();
    }

    private static IReadOnlyList<BridgeGuildProfessionRecord> ReadGuildProfessions(
        SqliteConnection connection,
        long memberId)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT skill_line, name, icon, skill_level, max_skill_level,
                   num_abilities
            FROM bridge_guild_professions
            WHERE member_id = $memberId
            ORDER BY name COLLATE NOCASE;
            """;
        command.Parameters.AddWithValue("$memberId", memberId);
        using var reader = command.ExecuteReader();
        var result = new List<BridgeGuildProfessionRecord>();
        while (reader.Read())
        {
            result.Add(new BridgeGuildProfessionRecord(
                reader.GetNullableInt32(0),
                reader.GetNullableString(1),
                reader.GetNullableString(2),
                reader.GetNullableInt32(3),
                reader.GetNullableInt32(4),
                reader.GetNullableInt32(5)));
        }
        return result;
    }

    private static IReadOnlyList<BridgeGuildBankTabRecord> ReadGuildBankTabs(
        SqliteConnection connection,
        long guildId)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT id, tab_index, name, icon, is_viewable, can_deposit,
                   remaining_withdrawals
            FROM bridge_guild_bank_tabs
            WHERE guild_id=$guildId
            ORDER BY tab_index;
            """;
        command.Parameters.AddWithValue("$guildId", guildId);
        using var reader = command.ExecuteReader();
        var tabs = new List<BridgeGuildBankTabRecord>();
        while (reader.Read())
        {
            tabs.Add(new BridgeGuildBankTabRecord(
                reader.GetInt64(0),
                reader.GetInt32(1),
                reader.GetNullableString(2),
                reader.GetNullableString(3),
                reader.GetInt64(4) != 0,
                reader.GetInt64(5) != 0,
                reader.GetNullableInt32(6),
                []));
        }
        reader.Close();
        return tabs.Select(tab => tab with
        {
            Items = ReadGuildBankItems(connection, tab.Id)
        }).ToArray();
    }

    private static IReadOnlyList<BridgeGuildBankItemRecord> ReadGuildBankItems(
        SqliteConnection connection,
        long tabId)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT slot, item_id, quantity, item_level, quality, name,
                   item_link, payload_json
            FROM bridge_guild_bank_items
            WHERE tab_id=$tabId ORDER BY slot;
            """;
        command.Parameters.AddWithValue("$tabId", tabId);
        using var reader = command.ExecuteReader();
        var result = new List<BridgeGuildBankItemRecord>();
        while (reader.Read())
        {
            var payload = reader.GetString(7);
            result.Add(new BridgeGuildBankItemRecord(
                reader.GetNullableInt32(0),
                reader.GetNullableInt32(1),
                reader.GetNullableInt32(2) ?? 1,
                reader.GetNullableInt32(3),
                reader.GetNullableInt32(4),
                reader.GetNullableString(5),
                reader.GetNullableString(6),
                GetTextureName(payload),
                GetStringArray(payload, "tooltipLines")));
        }
        return result;
    }

    private static IReadOnlyList<BridgeGuildEventRecord> ReadGuildEvents(
        SqliteConnection connection,
        long guildId)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT event_type, player1, player2, rank_name,
                   years_ago, months_ago, days_ago, hours_ago, occurred_at
            FROM bridge_guild_events
            WHERE guild_id = $guildId
            ORDER BY COALESCE(occurred_at, 0) DESC, id DESC;
            """;
        command.Parameters.AddWithValue("$guildId", guildId);
        using var reader = command.ExecuteReader();
        var result = new List<BridgeGuildEventRecord>();
        while (reader.Read())
        {
            result.Add(new BridgeGuildEventRecord(
                reader.GetNullableString(0),
                reader.GetNullableString(1),
                reader.GetNullableString(2),
                reader.GetNullableString(3),
                reader.GetNullableInt32(4),
                reader.GetNullableInt32(5),
                reader.GetNullableInt32(6),
                reader.GetNullableInt32(7),
                reader.GetNullableInt64(8)));
        }
        return result;
    }

    private static IReadOnlyList<BridgeGuildBankEventRecord> ReadGuildBankEvents(
        SqliteConnection connection,
        long guildId)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT kind, transaction_type, player_name, tab_index,
                   item_link, quantity, amount_copper,
                   years_ago, months_ago, days_ago, hours_ago, occurred_at
            FROM bridge_guild_bank_events
            WHERE guild_id = $guildId
              AND COALESCE(transaction_type, '') != 'depositSummary'
            ORDER BY COALESCE(occurred_at, 0) DESC, id DESC;
            """;
        command.Parameters.AddWithValue("$guildId", guildId);
        using var reader = command.ExecuteReader();
        var result = new List<BridgeGuildBankEventRecord>();
        while (reader.Read())
        {
            result.Add(new BridgeGuildBankEventRecord(
                reader.GetNullableString(0),
                reader.GetNullableString(1),
                reader.GetNullableString(2),
                reader.GetNullableInt32(3),
                reader.GetNullableString(4),
                reader.GetNullableInt32(5),
                reader.GetNullableInt64(6),
                reader.GetNullableInt32(7),
                reader.GetNullableInt32(8),
                reader.GetNullableInt32(9),
                reader.GetNullableInt32(10),
                reader.GetNullableInt64(11)));
        }
        return result;
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadOnly,
                Cache = SqliteCacheMode.Shared
            }.ToString());
        connection.Open();
        connection.CreateFunction<string?, string?>(
            "unicode_fold",
            value => value?.ToUpperInvariant(),
            isDeterministic: true);
        connection.CreateCollation(
            "UNICODE_NOCASE",
            (left, right) => string.Compare(
                left,
                right,
                StringComparison.OrdinalIgnoreCase));
        return connection;
    }

    private static (BridgeCharacterDetail Character, string PayloadJson) ReadCharacter(
        SqliteConnection connection,
        long characterId)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT id, name, realm, guid, class_name, class_token, race_name,
                   race_token, sex, level, faction, guild_name, guild_rank_name,
                   money, specialization_id, specialization_name, captured_at, bank_captured_at,
                   total_time_played, level_time_played,
                   payload_json
            FROM bridge_characters WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", characterId);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            throw new InvalidOperationException($"Character not found: {characterId}");
        }
        var detail = new BridgeCharacterDetail(
            reader.GetInt64(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetNullableString(3),
            reader.GetNullableString(4),
            reader.GetNullableString(5),
            reader.GetNullableString(6),
            reader.GetNullableString(7),
            reader.GetNullableInt32(8),
            reader.GetNullableInt32(9),
            reader.GetNullableString(10),
            reader.GetNullableString(11),
            reader.GetNullableString(12),
            reader.GetNullableInt64(13),
            reader.GetNullableInt32(14),
            reader.GetNullableString(15),
            null,
            reader.GetNullableInt64(16),
            reader.GetNullableInt64(17),
            reader.GetNullableInt64(18),
            reader.GetNullableInt64(19));
        var payloadJson = reader.GetString(20);
        detail = detail with
        {
            SpecializationIndex = GetIntProperty(payloadJson, "specializationIndex")
        };
        return (detail, payloadJson);
    }

    private static CharacterExtensions ParseCharacterExtensions(string payloadJson)
    {
        try
        {
            using var document = JsonDocument.Parse(payloadJson);
            var root = document.RootElement;
            return new CharacterExtensions(
                ParseStats(root),
                ParseCurrencies(root),
                ParseReputations(root),
                ParseLocation(root));
        }
        catch (JsonException)
        {
            return new CharacterExtensions(null, [], [], null);
        }
    }

    private static BridgeCharacterStats? ParseStats(JsonElement root)
    {
        if (!root.TryGetProperty("stats", out var stats)
            || stats.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        return new BridgeCharacterStats(
            ParsePrimaryStats(stats),
            ParseResourceStats(stats),
            ParseArmorStats(stats),
            ParseAttackStats(stats),
            ParseHasteStats(stats),
            ParseCritStats(stats),
            ParseMasteryStats(stats),
            ParseHitStats(stats),
            ParseExpertiseStats(stats),
            ParsePvpStats(stats),
            ParseDefenseStats(stats),
            ParseRegenStats(stats),
            ParseSpellBonusStats(stats));
    }

    private static BridgePrimaryStats? ParsePrimaryStats(JsonElement stats) =>
        !stats.TryGetProperty("primary", out var value) || value.ValueKind != JsonValueKind.Object
            ? null
            : new BridgePrimaryStats(
                GetJsonDouble(value, "strength"),
                GetJsonDouble(value, "agility"),
                GetJsonDouble(value, "stamina"),
                GetJsonDouble(value, "intellect"),
                GetJsonDouble(value, "spirit"));

    private static BridgeResourceStats? ParseResourceStats(JsonElement stats) =>
        !stats.TryGetProperty("resources", out var value) || value.ValueKind != JsonValueKind.Object
            ? null
            : new BridgeResourceStats(
                GetJsonDouble(value, "health"),
                GetJsonDouble(value, "healthMax"),
                GetJsonInt(value, "powerType"),
                value.GetNullableString("powerTypeName"),
                GetJsonDouble(value, "power"),
                GetJsonDouble(value, "powerMax"));

    private static BridgeArmorStats? ParseArmorStats(JsonElement stats) =>
        !stats.TryGetProperty("armor", out var value) || value.ValueKind != JsonValueKind.Object
            ? null
            : new BridgeArmorStats(
                GetJsonDouble(value, "armor"),
                GetJsonDouble(value, "effectiveArmor"),
                GetJsonDouble(value, "baseArmor"));

    private static BridgeAttackStats? ParseAttackStats(JsonElement stats) =>
        !stats.TryGetProperty("attack", out var value) || value.ValueKind != JsonValueKind.Object
            ? null
            : new BridgeAttackStats(
                GetJsonDouble(value, "attackPower"),
                GetJsonDouble(value, "rangedAttackPower"));

    private static BridgeHasteStats? ParseHasteStats(JsonElement stats) =>
        !stats.TryGetProperty("haste", out var value) || value.ValueKind != JsonValueKind.Object
            ? null
            : new BridgeHasteStats(
                GetJsonDouble(value, "melee"),
                GetJsonDouble(value, "spell"),
                GetJsonDouble(value, "ranged"));

    private static BridgeCritStats? ParseCritStats(JsonElement stats) =>
        !stats.TryGetProperty("crit", out var value) || value.ValueKind != JsonValueKind.Object
            ? null
            : new BridgeCritStats(
                GetJsonDouble(value, "melee"),
                GetJsonDouble(value, "spell"),
                GetJsonDouble(value, "ranged"));

    private static BridgeMasteryStats? ParseMasteryStats(JsonElement stats) =>
        !stats.TryGetProperty("mastery", out var value) || value.ValueKind != JsonValueKind.Object
            ? null
            : new BridgeMasteryStats(
                GetJsonDouble(value, "rating"),
                GetJsonDouble(value, "effect"));

    private static BridgeHitStats? ParseHitStats(JsonElement stats) =>
        !stats.TryGetProperty("hit", out var value) || value.ValueKind != JsonValueKind.Object
            ? null
            : new BridgeHitStats(
                ParseHitRating(value, "melee"),
                ParseHitRating(value, "spell"),
                ParseHitRating(value, "ranged"));

    private static BridgeHitRating? ParseHitRating(JsonElement hit, string name)
    {
        if (!hit.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        return new BridgeHitRating(
            GetJsonDouble(value, "rating"),
            GetJsonDouble(value, "chance"),
            GetJsonDouble(value, "modifier"));
    }

    private static BridgeExpertiseStats? ParseExpertiseStats(JsonElement stats) =>
        !stats.TryGetProperty("expertise", out var value) || value.ValueKind != JsonValueKind.Object
            ? null
            : new BridgeExpertiseStats(
                GetJsonDouble(value, "main"),
                GetJsonDouble(value, "offHand"),
                GetJsonDouble(value, "rating"));

    private static BridgePvpStats? ParsePvpStats(JsonElement stats) =>
        !stats.TryGetProperty("pvp", out var value) || value.ValueKind != JsonValueKind.Object
            ? null
            : new BridgePvpStats(
                GetJsonDouble(value, "power"),
                GetJsonDouble(value, "resilience"),
                GetJsonDouble(value, "powerHealing"));

    private static BridgeDefenseStats? ParseDefenseStats(JsonElement stats) =>
        !stats.TryGetProperty("defense", out var value) || value.ValueKind != JsonValueKind.Object
            ? null
            : new BridgeDefenseStats(
                GetJsonDouble(value, "dodge"),
                GetJsonDouble(value, "parry"),
                GetJsonDouble(value, "block"));

    private static BridgeRegenStats? ParseRegenStats(JsonElement stats) =>
        !stats.TryGetProperty("regen", out var value) || value.ValueKind != JsonValueKind.Object
            ? null
            : new BridgeRegenStats(
                GetJsonDouble(value, "mana"),
                GetJsonDouble(value, "combat"));

    private static BridgeSpellBonusStats? ParseSpellBonusStats(JsonElement stats)
    {
        if (!stats.TryGetProperty("spellBonus", out var value)
            || value.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        var schools = new List<BridgeSpellSchoolBonus>();
        if (value.TryGetProperty("schools", out var schoolsElement)
            && schoolsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var school in schoolsElement.EnumerateArray())
            {
                schools.Add(new BridgeSpellSchoolBonus(
                    GetJsonInt(school, "id"),
                    school.GetNullableString("name"),
                    GetJsonDouble(school, "bonusDamage")));
            }
        }
        return new BridgeSpellBonusStats(GetJsonDouble(value, "healing"), schools);
    }

    private static IReadOnlyList<BridgeCurrencyRecord> ParseCurrencies(JsonElement root)
    {
        if (!root.TryGetProperty("currencies", out var currencies)
            || currencies.ValueKind != JsonValueKind.Array)
        {
            return [];
        }
        var result = new List<BridgeCurrencyRecord>();
        foreach (var currency in currencies.EnumerateArray())
        {
            var name = currency.GetNullableString("name");
            if (string.IsNullOrWhiteSpace(name)) continue;
            result.Add(new BridgeCurrencyRecord(
                currency.GetNullableInt64("id"),
                name,
                currency.GetNullableInt64("count") ?? 0,
                currency.GetNullableString("icon"),
                currency.GetNullableInt64("weeklyCap"),
                currency.GetNullableInt64("weeklyEarned"),
                currency.GetNullableInt64("totalCap"),
                currency.GetBooleanOrDefault("isHeader"),
                currency.GetBooleanOrDefault("isWatched")));
        }
        return result;
    }

    private static IReadOnlyList<BridgeReputationRecord> ParseReputations(JsonElement root)
    {
        if (!root.TryGetProperty("reputations", out var reputations)
            || reputations.ValueKind != JsonValueKind.Array)
        {
            return [];
        }
        var result = new List<BridgeReputationRecord>();
        foreach (var reputation in reputations.EnumerateArray())
        {
            var name = reputation.GetNullableString("name");
            if (string.IsNullOrWhiteSpace(name)) continue;
            result.Add(new BridgeReputationRecord(
                name,
                GetJsonInt(reputation, "standingId"),
                reputation.GetNullableString("standingText"),
                GetJsonInt(reputation, "barMin"),
                GetJsonInt(reputation, "barMax"),
                GetJsonInt(reputation, "barValue"),
                reputation.GetBooleanOrDefault("atWarWith"),
                reputation.GetBooleanOrDefault("canToggleAtWar"),
                reputation.GetBooleanOrDefault("isHeader"),
                reputation.GetBooleanOrDefault("isCollapsed"),
                reputation.GetBooleanOrDefault("isWatched"),
                reputation.GetBooleanOrDefault("hasRep")));
        }
        return result;
    }

    private static BridgeCharacterLocation? ParseLocation(JsonElement root)
    {
        if (!root.TryGetProperty("location", out var location)
            || location.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        return new BridgeCharacterLocation(
            location.GetNullableString("zoneText"),
            location.GetNullableString("realZoneText"),
            location.GetNullableString("subZoneText"),
            location.GetNullableString("mapName"),
            GetJsonInt(location, "mapAreaId"),
            GetJsonDouble(location, "x"),
            GetJsonDouble(location, "y"),
            location.GetNullableString("instanceName"),
            location.GetNullableString("instanceType"),
            GetJsonInt(location, "difficulty"),
            location.GetNullableString("difficultyName"),
            location.GetBooleanOrDefault("isInInstance"),
            location.GetNullableString("bindLocation"),
            location.GetNullableString("bindZone"),
            location.GetNullableString("bindSubZone"));
    }

    private static double? GetJsonDouble(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value)
            || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }
        return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
            ? number
            : null;
    }

    private static int? GetJsonInt(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value)
            || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
        {
            return number;
        }
        return value.ValueKind == JsonValueKind.True ? 1
            : value.ValueKind == JsonValueKind.False ? 0
            : null;
    }

    private sealed record CharacterExtensions(
        BridgeCharacterStats? Stats,
        IReadOnlyList<BridgeCurrencyRecord> Currencies,
        IReadOnlyList<BridgeReputationRecord> Reputations,
        BridgeCharacterLocation? Location);

    private static IReadOnlyList<BridgeItemRecord> ReadItems(
        SqliteConnection connection,
        long characterId,
        string storage)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT bag, slot, item_id, enchant_id, gem1_id, gem2_id, gem3_id,
                   gem4_id, reforge_id, upgrade_id, quantity, item_level,
                   quality, name, item_link, payload_json
            FROM bridge_items
            WHERE character_id = $characterId AND storage = $storage
            ORDER BY COALESCE(bag, -99), COALESCE(slot, 0);
            """;
        command.Parameters.AddWithValue("$characterId", characterId);
        command.Parameters.AddWithValue("$storage", storage);
        using var reader = command.ExecuteReader();
        var result = new List<BridgeItemRecord>();
        while (reader.Read())
        {
            var payload = reader.GetString(15);
            result.Add(new BridgeItemRecord(
                reader.GetNullableInt32(0),
                reader.GetNullableInt32(1),
                reader.GetNullableInt32(2),
                reader.GetNullableInt32(3),
                [reader.GetNullableInt32(4), reader.GetNullableInt32(5),
                 reader.GetNullableInt32(6), reader.GetNullableInt32(7)],
                reader.GetNullableInt32(8),
                reader.GetNullableInt32(9),
                reader.GetNullableInt32(10) ?? 1,
                reader.GetNullableInt32(11),
                reader.GetNullableInt32(12),
                reader.GetNullableString(13),
                reader.GetNullableString(14),
                GetTextureName(payload),
                GetStringProperty(payload, "enchantName"),
                GetGemNames(payload),
                GetStringArray(payload, "tooltipLines"),
                GetStringArray(payload, "enchantLines"),
                GetStringArray(payload, "reforgeLines"),
                GetStringArray(payload, "upgradeLines"),
                GetIntProperty(payload, "upgradeLevel"),
                GetIntProperty(payload, "maxUpgradeLevel"),
                GetIntProperty(payload, "baseItemLevel"),
                GetIntProperty(payload, "itemLevelIncrease"),
                GetIntProperty(payload, "equipSlot"),
                GetItemStats(payload)));
        }
        return result;
    }

    private static Dictionary<int, string> BuildTextureFallback(
        params IReadOnlyList<BridgeItemRecord>[] itemGroups)
    {
        var result = new Dictionary<int, string>();
        foreach (var items in itemGroups)
        {
            foreach (var item in items)
            {
                if (item.ItemId is not > 0
                    || string.IsNullOrWhiteSpace(item.TextureName)) continue;
                result.TryAdd(item.ItemId.Value, item.TextureName);
            }
        }

        return result;
    }

    private static IReadOnlyList<BridgeItemRecord> ApplyTextureFallback(
        IReadOnlyList<BridgeItemRecord> items,
        IReadOnlyDictionary<int, string> fallback)
    {
        if (fallback.Count == 0) return items;
        return items
            .Select(item => string.IsNullOrWhiteSpace(item.TextureName)
                && item.ItemId is int itemId
                && fallback.TryGetValue(itemId, out var texture)
                    ? item with { TextureName = texture }
                    : item)
            .ToList();
    }

    internal static string? GetItemTexturePath(string payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            if (!document.RootElement.TryGetProperty("texture", out var texture)
                || texture.ValueKind != JsonValueKind.String) return null;
            var value = texture.GetString();
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static string SetItemTexturePath(string payload, string texturePath)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            using var stream = new MemoryStream();
            using var writer = new Utf8JsonWriter(stream);
            writer.WriteStartObject();
            var wroteTexture = false;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.NameEquals("texture"))
                {
                    writer.WriteString("texture", texturePath);
                    wroteTexture = true;
                    continue;
                }

                property.WriteTo(writer);
            }

            if (!wroteTexture)
            {
                writer.WriteString("texture", texturePath);
            }

            writer.WriteEndObject();
            writer.Flush();
            return Encoding.UTF8.GetString(stream.ToArray());
        }
        catch (JsonException)
        {
            return payload;
        }
    }

    private static IReadOnlyList<BridgeTalentRecord> ReadTalents(
        SqliteConnection connection,
        long characterId)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT tier, column_index, spell_id, name, selected
            FROM bridge_talents WHERE character_id = $id
            ORDER BY talent_group, tier, column_index;
            """;
        command.Parameters.AddWithValue("$id", characterId);
        using var reader = command.ExecuteReader();
        var result = new List<BridgeTalentRecord>();
        while (reader.Read())
        {
            result.Add(new BridgeTalentRecord(
                reader.GetNullableInt32(0), reader.GetNullableInt32(1),
                reader.GetNullableInt32(2), reader.GetNullableString(3),
                reader.GetInt64(4) != 0));
        }
        return result;
    }

    private static IReadOnlyList<BridgeGlyphRecord> ReadGlyphs(
        SqliteConnection connection,
        long characterId)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT socket, glyph_type, spell_id, name, enabled
            FROM bridge_glyphs WHERE character_id = $id ORDER BY glyph_group, socket;
            """;
        command.Parameters.AddWithValue("$id", characterId);
        using var reader = command.ExecuteReader();
        var result = new List<BridgeGlyphRecord>();
        while (reader.Read())
        {
            result.Add(new BridgeGlyphRecord(
                reader.GetNullableInt32(0), reader.GetNullableInt32(1),
                reader.GetNullableInt32(2), reader.GetNullableString(3),
                reader.GetInt64(4) != 0));
        }
        return result;
    }

    private static IReadOnlyList<BridgeQuestRecord> ReadQuests(
        SqliteConnection connection,
        long characterId)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT quest_id, title, level, suggested_group, completion_state,
                   payload_json, quest_log_index
            FROM bridge_quests WHERE character_id = $id
            ORDER BY quest_log_index;
            """;
        command.Parameters.AddWithValue("$id", characterId);
        using var reader = command.ExecuteReader();
        var result = new List<BridgeQuestRecord>();
        while (reader.Read())
        {
            var payload = reader.GetString(5);
            var record = new BridgeQuestRecord(
                reader.GetNullableInt32(0), reader.GetNullableString(1),
                reader.GetNullableInt32(2), reader.GetNullableInt32(3),
                reader.GetNullableInt32(4),
                GetQuestObjectives(payload),
                GetStringProperty(payload, "header"),
                reader.GetNullableInt32(6));
            if (!record.IsLegacyHeader)
            {
                result.Add(record);
            }
        }
        return result;
    }

    private static IReadOnlyList<BridgeSocialRecord> ReadSocial(
        SqliteConnection connection,
        long characterId,
        string kind)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT name, level, class_name, area, connected, status, note
            FROM bridge_social
            WHERE character_id = $id AND kind = $kind
            ORDER BY connected DESC, name COLLATE NOCASE;
            """;
        command.Parameters.AddWithValue("$id", characterId);
        command.Parameters.AddWithValue("$kind", kind);
        using var reader = command.ExecuteReader();
        var result = new List<BridgeSocialRecord>();
        while (reader.Read())
        {
            result.Add(new BridgeSocialRecord(
                reader.GetNullableString(0), reader.GetNullableInt32(1),
                reader.GetNullableString(2), reader.GetNullableString(3),
                reader.GetInt64(4) != 0, reader.GetNullableString(5),
                reader.GetNullableString(6)));
        }
        return result;
    }

    private static IReadOnlyList<BridgeQuestObjective> GetQuestObjectives(
        string payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            if (!document.RootElement.TryGetProperty("objectives", out var objectives)
                || objectives.ValueKind != JsonValueKind.Array) return [];
            return objectives.EnumerateArray()
                .Select(objective => new BridgeQuestObjective(
                    objective.GetNullableString("description") ?? string.Empty,
                    objective.GetBooleanOrDefault("finished")))
                .Where(objective => !string.IsNullOrWhiteSpace(objective.Description))
                .ToArray();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string? GetTextureName(string payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            if (!document.RootElement.TryGetProperty("texture", out var texture)
                || texture.ValueKind != JsonValueKind.String) return null;
            var value = texture.GetString()?.Replace('\\', '/');
            return string.IsNullOrWhiteSpace(value)
                ? null
                : Path.GetFileNameWithoutExtension(value).ToLowerInvariant();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? GetStringProperty(string payload, string propertyName)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            return document.RootElement.TryGetProperty(propertyName, out var value)
                   && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IReadOnlyList<string> GetGemNames(string payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            if (!document.RootElement.TryGetProperty("gemNames", out var gems)
                || gems.ValueKind != JsonValueKind.Array) return [];
            return gems.EnumerateArray()
                .Select(gem => gem.TryGetProperty("name", out var name)
                               && name.ValueKind == JsonValueKind.String
                    ? name.GetString()
                    : null)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Cast<string>()
                .ToArray();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static IReadOnlyList<string> GetStringArray(
        string payload,
        string propertyName)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            if (!document.RootElement.TryGetProperty(propertyName, out var values)
                || values.ValueKind != JsonValueKind.Array) return [];
            return values.EnumerateArray()
                .Where(value => value.ValueKind == JsonValueKind.String)
                .Select(value => value.GetString())
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Cast<string>()
                .ToArray();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static int? GetIntProperty(string payload, string propertyName)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            return document.RootElement.TryGetProperty(propertyName, out var value)
                   && value.TryGetInt32(out var number)
                ? number
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static int[] GetItemStats(string payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            if (!document.RootElement.TryGetProperty("itemStats", out var value)
                || value.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var result = new int[BridgeItemRecord.StatCount];
            var index = 0;
            foreach (var element in value.EnumerateArray())
            {
                if (index >= result.Length) break;
                result[index++] = element.TryGetInt32(out var number) ? number : 0;
            }
            return result;
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

public sealed record BridgeAccountSummary(long Id, string Name, int CharacterCount)
{
    public string DisplayName => $"{Name} · {CharacterCount}";
}

public sealed record BridgeCharacterSummary(
    long Id, string Name, string Realm, string? ClassName, string? ClassToken,
    int? Level, string? GuildName, string? GuildRankName,
    string? SpecializationName, long? Money, long? CapturedAt,
    long? TotalTimePlayed)
{
    public string LevelAndClass => $"Уровень {Level ?? 0} · {ClassName ?? "Класс неизвестен"}";
    public string PlayedTimeText => BridgePlayedTime.FormatCompact(TotalTimePlayed);
    public string Initial => string.IsNullOrWhiteSpace(Name) ? "?" : Name[..1].ToUpperInvariant();
}

public sealed record BridgeCharacterDetail(
    long Id, string Name, string Realm, string? Guid, string? ClassName,
    string? ClassToken, string? RaceName, string? RaceToken, int? Sex,
    int? Level, string? Faction, string? GuildName, string? GuildRankName,
    long? Money, int? SpecializationId, string? SpecializationName, int? SpecializationIndex,
    long? CapturedAt,
    long? BankCapturedAt, long? TotalTimePlayed, long? LevelTimePlayed)
{
    public IReadOnlyList<BridgeItemRecord> Equipment { get; init; } = [];
    public IReadOnlyList<BridgeItemRecord> Inventory { get; init; } = [];
    public IReadOnlyList<BridgeItemRecord> Bank { get; init; } = [];
    public IReadOnlyList<BridgeTalentRecord> Talents { get; init; } = [];
    public IReadOnlyList<BridgeGlyphRecord> Glyphs { get; init; } = [];
    public IReadOnlyList<BridgeQuestRecord> Quests { get; init; } = [];
    public IReadOnlyList<BridgeSocialRecord> Friends { get; init; } = [];
    public IReadOnlyList<BridgeSocialRecord> Ignores { get; init; } = [];
    public BridgeCharacterStats? Stats { get; init; }
    public IReadOnlyList<BridgeCurrencyRecord> Currencies { get; init; } = [];
    public IReadOnlyList<BridgeReputationRecord> Reputations { get; init; } = [];
    public BridgeCharacterLocation? Location { get; init; }
    public IReadOnlyList<BridgePvpEventRecord> Kills { get; init; } = [];
    public IReadOnlyList<BridgePvpEventRecord> Attackers { get; init; } = [];
    public IReadOnlyList<BridgePvpEventRecord> Deaths { get; init; } = [];
    public IReadOnlyList<BridgeChatMessageRecord> WorldMessages { get; init; } = [];
    public IReadOnlyList<BridgeWhisperConversationRecord> WhisperConversations { get; init; } = [];
    public IReadOnlyList<BridgeChatSessionRecord> ChatSessions { get; init; } = [];
}

public sealed record BridgePvpEventRecord(
    string EventId,
    string Kind,
    long OccurredAt,
    string? OpponentGuid,
    string? OpponentName,
    string? OpponentClassName,
    string? OpponentClassToken,
    string? OpponentRaceName,
    int? OpponentSex,
    string? ZoneText,
    string? SubZoneText,
    string? MapName,
    int? MapAreaId,
    double? X,
    double? Y,
    string? InstanceName,
    string? InstanceType)
{
    public string DisplayName => string.IsNullOrWhiteSpace(OpponentName)
        ? "Неизвестный игрок"
        : OpponentName;

    public string CharacterText
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(OpponentRaceName)) parts.Add(OpponentRaceName);
            if (!string.IsNullOrWhiteSpace(OpponentClassName)) parts.Add(OpponentClassName);
            return parts.Count == 0 ? "Игрок" : string.Join(" · ", parts);
        }
    }

    public string OccurredText =>
        DateTimeOffset.FromUnixTimeSeconds(OccurredAt).ToLocalTime().ToString("g");

    public string LocationText
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(ZoneText)) parts.Add(ZoneText);
            if (!string.IsNullOrWhiteSpace(SubZoneText)
                && !string.Equals(SubZoneText, ZoneText, StringComparison.OrdinalIgnoreCase))
            {
                parts.Add(SubZoneText);
            }
            if (X is not null && Y is not null && (X != 0 || Y != 0))
            {
                parts.Add($"{X.Value * 100:F1}%, {Y.Value * 100:F1}%");
            }
            return parts.Count == 0 ? "Локация неизвестна" : string.Join(" · ", parts);
        }
    }
}

public sealed record BridgeChatMessageRecord(
    string EventId,
    string Kind,
    long OccurredAt,
    string? Sender,
    string? SenderClassToken,
    string Message,
    string? ChannelName,
    string? SessionId)
{
    public string SenderText => string.IsNullOrWhiteSpace(Sender) ? "?" : Sender;
    public string OccurredText =>
        DateTimeOffset.FromUnixTimeSeconds(OccurredAt).ToLocalTime().ToString("HH:mm");
    public string DisplayText => $"[{OccurredText}] {SenderText}: {Message}";
    public IReadOnlyList<BridgeChatTextSegment> Segments => BuildSegments();
    private string? ChannelLabel => Kind switch
    {
        "world" => string.IsNullOrWhiteSpace(ChannelName) ? "Мир" : ChannelName,
        "guild" => "Гильдия",
        "officer" => "Офицеры",
        "say" => "Сказать",
        "yell" => "Крик",
        _ => null
    };

    private string ChannelColor => Kind switch
    {
        "guild" => "#40FF40",
        "officer" => "#00C000",
        "say" => "#FFFFFF",
        "yell" => "#FF4040",
        _ => "#FFD100"
    };

    public string SenderColor => SenderClassToken switch
    {
        "DEATHKNIGHT" => "#C41E3A",
        "DRUID" => "#FF7C0A",
        "HUNTER" => "#AAD372",
        "MAGE" => "#3FC7EB",
        "MONK" => "#00FF98",
        "PALADIN" => "#F48CBA",
        "PRIEST" => "#FFFFFF",
        "ROGUE" => "#FFF468",
        "SHAMAN" => "#0070DD",
        "WARLOCK" => "#8788EE",
        "WARRIOR" => "#C69B6D",
        _ => "#F2E6D8"
    };

    private static readonly Regex WowLinkRegex = new(
        @"\|c(?<color>[0-9A-Fa-f]{8})\|H(?<link>[^|]+)\|h(?<label>.*?)\|h\|r|\|H(?<link2>[^|]+)\|h(?<label2>.*?)\|h",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex TextChunkRegex = new(@"\S+\s*|\s+", RegexOptions.Compiled);

    private IReadOnlyList<BridgeChatTextSegment> BuildSegments()
    {
        var segments = new List<BridgeChatTextSegment>
        {
            new(OccurredText + " ", "#FFD100", true)
        };
        if (ChannelLabel is { Length: > 0 } channelLabel)
        {
            segments.Add(new("[" + channelLabel + "] ", ChannelColor, true));
        }
        segments.AddRange([
            new("[", SenderColor, true),
            new(SenderText, SenderColor, true),
            new("]: ", SenderColor, true)
        ]);

        AppendMessageSegments(segments, Message);
        return segments;
    }

    private static void AppendMessageSegments(List<BridgeChatTextSegment> segments, string message)
    {
        if (string.IsNullOrEmpty(message)) return;

        var offset = 0;
        foreach (Match match in WowLinkRegex.Matches(message))
        {
            if (match.Index > offset)
            {
                AppendPlainTextSegments(segments, message[offset..match.Index]);
            }

            var color = match.Groups["color"].Success
                ? ToAvaloniaColor(match.Groups["color"].Value)
                : "#FFFFFF";
            var label = match.Groups["label"].Success
                ? match.Groups["label"].Value
                : match.Groups["label2"].Value;

            if (!string.IsNullOrEmpty(label))
            {
                segments.Add(new BridgeChatTextSegment(CleanWowText(label), color));
            }

            offset = match.Index + match.Length;
        }

        if (offset < message.Length)
        {
            AppendPlainTextSegments(segments, message[offset..]);
        }
    }

    private static void AppendPlainTextSegments(List<BridgeChatTextSegment> segments, string text)
    {
        var cleaned = CleanWowText(text);
        if (cleaned.Length == 0) return;

        foreach (Match match in TextChunkRegex.Matches(cleaned))
        {
            if (match.Value.Length > 0)
            {
                segments.Add(new BridgeChatTextSegment(match.Value, "#F2E6D8"));
            }
        }
    }

    private static string CleanWowText(string text) =>
        text.Replace("|r", string.Empty, StringComparison.Ordinal);

    private static string ToAvaloniaColor(string wowArgb)
    {
        if (wowArgb.Length != 8) return "#FFFFFF";
        return "#" + wowArgb[2..].ToUpperInvariant();
    }
}

public sealed record BridgeChatSearchResultRecord(
    BridgeChatMessageRecord Message,
    string OwnerCharacter,
    string Realm)
{
    public string ChannelText => Message.Kind switch
    {
        "world" => "world",
        "guild" => "guild",
        "officer" => "officer",
        "whisper" => "whisper",
        "party" => "party",
        "raid" => "raid",
        "instance" => "instance",
        "say" => "say",
        "yell" => "yell",
        _ => Message.Kind
    };

    public string ContextText => $"{ChannelText} / {OwnerCharacter} / {Realm}";
    public string OccurredText =>
        DateTimeOffset.FromUnixTimeSeconds(Message.OccurredAt).ToLocalTime().ToString("dd.MM.yyyy HH:mm");
    public string SenderColor => Message.SenderColor;
}

public sealed record BridgeWorldAuthorRecord(
    string Name,
    int MessageCount,
    long LastAt,
    string? LastMessage,
    string? ClassName,
    string? ClassToken,
    string? GuildName)
{
    public string LastText =>
        DateTimeOffset.FromUnixTimeSeconds(LastAt).ToLocalTime().ToString("dd.MM.yyyy HH:mm");

    public string ClassColor => ClassToken switch
    {
        "DEATHKNIGHT" => "#C41E3A",
        "DRUID" => "#FF7C0A",
        "HUNTER" => "#AAD372",
        "MAGE" => "#3FC7EB",
        "MONK" => "#00FF98",
        "PALADIN" => "#F48CBA",
        "PRIEST" => "#F5F5F5",
        "ROGUE" => "#FFF468",
        "SHAMAN" => "#0070DD",
        "WARLOCK" => "#8788EE",
        "WARRIOR" => "#C69B6D",
        _ => "#F0F3F7"
    };

    public string MetaText
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(ClassName)) parts.Add(ClassName);
            if (!string.IsNullOrWhiteSpace(GuildName)) parts.Add($"<{GuildName}>");
            parts.Add($"{MessageCount:N0} msg");
            parts.Add(LastText);
            return string.Join(" / ", parts);
        }
    }
}

public sealed record BridgeChatTextSegment(string Text, string Color, bool IsBold = false);

public sealed record BridgeWhisperConversationRecord(
    string Participant,
    int MessageCount,
    long LastAt,
    IReadOnlyList<BridgeChatMessageRecord> Messages)
{
    public string Title => Participant;
    public string Summary => $"{MessageCount:N0} messages · {LastText}";
    public string LastText =>
        DateTimeOffset.FromUnixTimeSeconds(LastAt).ToLocalTime().ToString("g");
}

public sealed record BridgeChatSessionRecord(
    string SessionId,
    string Kind,
    string Name,
    long StartedAt,
    string? InstanceName,
    string? InstanceType,
    string? DifficultyName,
    int? GroupSize,
    int MessageCount,
    long LastAt)
{
    public IReadOnlyList<BridgeChatMessageRecord> Messages { get; init; } = [];
    public string KindText => Kind switch
    {
        "party" => "Group",
        "raid" => "Raid",
        "instance" => "Dungeon",
        _ => Kind
    };
    public string Title => string.IsNullOrWhiteSpace(InstanceName) ? Name : InstanceName;
    public string StartedText =>
        DateTimeOffset.FromUnixTimeSeconds(StartedAt).ToLocalTime().ToString("g");
    public string Summary
    {
        get
        {
            var parts = new List<string> { KindText, StartedText };
            if (!string.IsNullOrWhiteSpace(DifficultyName)) parts.Add(DifficultyName);
            if (GroupSize is > 0) parts.Add($"{GroupSize} players");
            parts.Add($"{MessageCount:N0} messages");
            return string.Join(" · ", parts);
        }
    }
}

public sealed record BridgeCharacterStats(
    BridgePrimaryStats? Primary,
    BridgeResourceStats? Resources,
    BridgeArmorStats? Armor,
    BridgeAttackStats? Attack,
    BridgeHasteStats? Haste,
    BridgeCritStats? Crit,
    BridgeMasteryStats? Mastery,
    BridgeHitStats? Hit,
    BridgeExpertiseStats? Expertise,
    BridgePvpStats? Pvp,
    BridgeDefenseStats? Defense,
    BridgeRegenStats? Regen,
    BridgeSpellBonusStats? SpellBonus);

public sealed record BridgePrimaryStats(
    double? Strength, double? Agility, double? Stamina,
    double? Intellect, double? Spirit);

public sealed record BridgeResourceStats(
    double? Health, double? HealthMax, int? PowerType, string? PowerTypeName,
    double? Power, double? PowerMax);

public sealed record BridgeArmorStats(
    double? Armor, double? EffectiveArmor, double? BaseArmor);

public sealed record BridgeAttackStats(double? AttackPower, double? RangedAttackPower);

public sealed record BridgeHasteStats(double? Melee, double? Spell, double? Ranged);

public sealed record BridgeCritStats(double? Melee, double? Spell, double? Ranged);

public sealed record BridgeMasteryStats(double? Rating, double? Effect);

public sealed record BridgeHitStats(
    BridgeHitRating? Melee, BridgeHitRating? Spell, BridgeHitRating? Ranged);

public sealed record BridgeHitRating(double? Rating, double? Chance, double? Modifier);

public sealed record BridgeExpertiseStats(double? Main, double? OffHand, double? Rating);

public sealed record BridgePvpStats(
    double? Power, double? Resilience, double? PowerHealing);

public sealed record BridgeDefenseStats(double? Dodge, double? Parry, double? Block);

public sealed record BridgeRegenStats(double? Mana, double? Combat);

public sealed record BridgeSpellBonusStats(
    double? Healing, IReadOnlyList<BridgeSpellSchoolBonus> Schools);

public sealed record BridgeSpellSchoolBonus(int? Id, string? Name, double? BonusDamage);

public sealed record BridgeCurrencyRecord(
    long? Id, string Name, long Count, string? Icon,
    long? WeeklyCap, long? WeeklyEarned, long? TotalCap,
    bool IsHeader, bool IsWatched)
{
    public string? TextureName => Icon?.Replace('\\', '/').Split('/').LastOrDefault();
    public string CountText => Count.ToString("N0");
    public string LimitText
    {
        get
        {
            var parts = new List<string>();
            var weeklyCap = FormatCurrencyLimit(WeeklyCap);
            var weeklyEarned = FormatCurrencyLimit(WeeklyEarned);
            var totalCap = FormatCurrencyLimit(TotalCap);
            if (weeklyCap is > 0)
            {
                parts.Add(
                    weeklyEarned is not null
                        ? $"Неделя: {weeklyEarned:N0}/{weeklyCap:N0}"
                        : $"Неделя: до {weeklyCap:N0}");
            }
            if (totalCap is > 0) parts.Add($"Макс.: {totalCap:N0}");
            return parts.Count == 0 ? string.Empty : string.Join(" · ", parts);
        }
    }

    private static long? FormatCurrencyLimit(long? value)
    {
        if (value is not > 0) return value;
        return value >= 100 ? value / 100 : value;
    }
}

public sealed record BridgeReputationRecord(
    string Name, int? StandingId, string? StandingText,
    int? BarMin, int? BarMax, int? BarValue,
    bool AtWarWith, bool CanToggleAtWar, bool IsHeader, bool IsCollapsed,
    bool IsWatched, bool HasRep)
{
    public double? ProgressPercent => BarMax > BarMin && BarValue is not null
        ? (BarValue.Value - BarMin!.Value) / (double)(BarMax!.Value - BarMin.Value) * 100
        : null;
    public double ProgressBarValue => ProgressPercent ?? 0;
    public bool HasProgress => ProgressPercent is not null;
    public string ProgressText => BarMax > BarMin && BarValue is not null
        ? $"{BarValue:N0} / {BarMax:N0}"
        : string.Empty;
    public string FlagsText
    {
        get
        {
            var parts = new List<string>();
            if (AtWarWith) parts.Add("Война");
            if (IsWatched) parts.Add("Отслеживается");
            if (HasRep) parts.Add("Репутация");
            return string.Join(" · ", parts);
        }
    }
}

public sealed record BridgeCharacterLocation(
    string? ZoneText, string? RealZoneText, string? SubZoneText,
    string? MapName, int? MapAreaId, double? X, double? Y,
    string? InstanceName, string? InstanceType, int? Difficulty,
    string? DifficultyName, bool IsInInstance, string? BindLocation,
    string? BindZone, string? BindSubZone)
{
    public string CoordinatesText => X is not null && Y is not null && (X != 0 || Y != 0)
        ? $"{X.Value * 100:F1}% · {Y.Value * 100:F1}%"
        : "—";
    public string InstanceText => IsInInstance
        ? $"{InstanceName ?? "Инстанс"} · {DifficultyName ?? InstanceType ?? "—"}"
        : "Открытый мир";
}

public sealed record BridgeItemRecord(
    int? Bag, int? Slot, int? ItemId, int? EnchantId, int?[] GemIds,
    int? ReforgeId, int? UpgradeId, int Quantity, int? ItemLevel, int? Quality,
    string? Name, string? ItemLink, string? TextureName, string? EnchantName,
    IReadOnlyList<string> GemNames, IReadOnlyList<string> TooltipLines,
    IReadOnlyList<string> EnchantLines, IReadOnlyList<string> ReforgeLines,
    IReadOnlyList<string> UpgradeLines, int? UpgradeLevel, int? MaxUpgradeLevel,
    int? BaseItemLevel, int? ItemLevelIncrease, int? EquipSlot, int[]? ItemStats)
{
    public const int StatCount = 8;

    public int[] ResolvedItemStats
    {
        get
        {
            if (ItemStats is null || ItemStats.Length == 0)
            {
                return new int[StatCount];
            }

            if (ItemStats.Length >= StatCount)
            {
                return ItemStats;
            }

            var padded = new int[StatCount];
            Array.Copy(ItemStats, padded, ItemStats.Length);
            return padded;
        }
    }

    public bool HasItemStats => ResolvedItemStats.Any(value => value > 0);
    public string DisplayName => Name ?? $"Предмет #{ItemId}";
    public string Position => Bag is null ? $"Ячейка {Slot}" : $"Сумка {Bag}, ячейка {Slot}";
    private UpgradeData ResolvedUpgrade =>
        UpgradeLevel > 0 || MaxUpgradeLevel > 0 || ItemLevelIncrease > 0
            ? new UpgradeData(
                UpgradeLevel ?? 0,
                MaxUpgradeLevel ?? 0,
                ItemLevelIncrease ?? ((UpgradeLevel ?? 0) * 4))
            : UpgradeData.ForId(UpgradeId);
    public int? EffectiveItemLevel =>
        BaseItemLevel is not null && ItemLevelIncrease is > 0
            ? BaseItemLevel + ItemLevelIncrease
            : ResolvedUpgrade.Increase > 0
                ? ItemLevel + ResolvedUpgrade.Increase
                : ItemLevel;
    public int? ResolvedBaseItemLevel =>
        BaseItemLevel ?? (EffectiveItemLevel - ResolvedUpgrade.Increase);
    public string ItemLevelText => ResolvedUpgrade.Increase > 0
        ? $"iLvl {EffectiveItemLevel} · базовый {ResolvedBaseItemLevel}"
        : $"iLvl {EffectiveItemLevel?.ToString() ?? "—"}";
    public string Details => Quantity > 1
        ? $"{ItemLevelText} · ×{Quantity}"
        : ItemLevelText;
    public string QuantityText => $"×{Quantity}";
    public bool IsStack => Quantity > 1;
    public string TooltipText => TooltipLines.Count == 0
        ? DisplayName
        : string.Join(Environment.NewLine, TooltipLines);
    public string Enhancements
    {
        get
        {
            var parts = new List<string>();
            if (EnchantLines.Count > 0)
            {
                parts.Add($"Чары: {SummarizeDifference(EnchantLines)}");
            }
            else if (!string.IsNullOrWhiteSpace(EnchantName))
            {
                parts.Add($"Чары: {EnchantName}");
            }
            else if (EnchantId > 0)
            {
                parts.Add($"Чары: ID {EnchantId}");
            }

            if (GemNames.Count > 0)
            {
                parts.Add($"Камни: {string.Join(", ", GemNames)}");
            }
            else
            {
                var gems = GemIds.Where(id => id > 0).ToArray();
                if (gems.Length > 0) parts.Add($"Камни: ID {string.Join(", ", gems)}");
            }

            if (ResolvedUpgrade.Current > 0)
            {
                parts.Add(
                    $"Улучшение: {ResolvedUpgrade.Current}/{ResolvedUpgrade.Maximum} "
                    + $"(+{ResolvedUpgrade.Increase} ilvl)");
            }
            else if (UpgradeLines.Count > 0)
            {
                parts.Add($"Улучшение: {SummarizeDifference(UpgradeLines)}");
            }
            else if (UpgradeId > 0)
            {
                parts.Add($"Улучшение: ID {UpgradeId}");
            }

            return parts.Count == 0 ? "Без улучшений" : string.Join(" · ", parts);
        }
    }

    private static string SummarizeDifference(IReadOnlyList<string> lines)
    {
        var useful = lines
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(4)
            .ToArray();
        return useful.Length == 0 ? "есть" : string.Join("; ", useful);
    }

    private static bool ContainsAny(string value, params string[] needles) =>
        needles.Any(needle => value.Contains(needle, StringComparison.OrdinalIgnoreCase));

    private readonly record struct UpgradeData(int Current, int Maximum, int Increase)
    {
        public static UpgradeData ForId(int? id) => id switch
        {
            1 => new(1, 1, 8),
            373 => new(1, 3, 4), 374 => new(2, 3, 8),
            375 => new(1, 3, 4), 376 => new(2, 3, 4), 377 => new(3, 3, 4),
            378 => new(0, 0, 7), 379 => new(1, 2, 4), 380 => new(2, 2, 4),
            445 => new(0, 2, 0), 446 => new(1, 2, 4), 447 => new(2, 2, 8),
            451 => new(0, 1, 0), 452 => new(1, 1, 8),
            453 => new(0, 2, 0), 454 => new(1, 2, 4), 455 => new(2, 2, 8),
            456 => new(0, 1, 0), 457 => new(1, 1, 8),
            458 => new(0, 4, 0), 459 => new(1, 4, 4), 460 => new(2, 4, 8),
            461 => new(3, 4, 12), 462 => new(4, 4, 16),
            465 => new(0, 2, 0), 466 => new(1, 2, 4), 467 => new(2, 2, 8),
            468 => new(0, 4, 0), 469 => new(1, 4, 4), 470 => new(2, 4, 8),
            471 => new(3, 4, 12), 472 => new(4, 4, 16),
            491 => new(0, 4, 0), 492 => new(1, 4, 4), 493 => new(2, 4, 8),
            494 => new(0, 6, 0), 495 => new(1, 6, 4), 496 => new(2, 6, 8),
            497 => new(3, 6, 12), 498 => new(4, 6, 16),
            503 => new(3, 3, 1), 504 => new(3, 4, 12), 505 => new(4, 4, 16),
            506 => new(5, 6, 20), 507 => new(6, 6, 24),
            529 => new(0, 2, 0), 530 => new(1, 2, 5), 531 => new(2, 2, 10),
            535 => new(1, 3, 15), 536 => new(2, 3, 30),
            537 => new(3, 3, 45), 538 => new(0, 3, 0),
            _ => default
        };
    }
}

public sealed record BridgeTalentRecord(int? Tier, int? Column, int? SpellId, string? Name, bool Selected)
{
    public string DisplayName => Name ?? $"Талант #{SpellId}";
    public string Position => $"Ряд {Tier}, вариант {Column}";
}

public sealed record BridgeGlyphRecord(int? Socket, int? GlyphType, int? SpellId, string? Name, bool Enabled)
{
    public string DisplayName => Name ?? (SpellId is null ? "Пустая ячейка" : $"Символ #{SpellId}");
    public string Position => $"Ячейка {Socket}";
}

public sealed record BridgeQuestRecord(
    int? QuestId, string? Title, int? Level, int? SuggestedGroup,
    int? CompletionState, IReadOnlyList<BridgeQuestObjective> Objectives,
    string? Header, int? QuestLogIndex)
{
    public string DisplayTitle => Title ?? $"Задание #{QuestId}";
    public string Details => $"Уровень {Level ?? 0}"
                             + (SuggestedGroup > 0 ? $" · группа {SuggestedGroup}" : string.Empty);
    public string State => CompletionState == 1 ? "Готово к сдаче" : "В процессе";
    public string ObjectivesText => Objectives.Count == 0
        ? "Цели не указаны"
        : string.Join(
            Environment.NewLine,
            Objectives.Select(objective =>
                $"{(objective.Finished ? "✓" : "•")} {objective.Description}"));
    public string GroupName => string.IsNullOrWhiteSpace(Header)
        ? "Прочие задания"
        : Header;
    public bool IsLegacyHeader =>
        QuestId is null or 0
        && Level is null or 0
        && SuggestedGroup is null or 0
        && Objectives.Count == 0;
}

public sealed record BridgeQuestObjective(string Description, bool Finished);

public sealed record BridgeSocialRecord(
    string? Name, int? Level, string? ClassName, string? Area,
    bool Connected, string? Status, string? Note)
{
    public string DisplayName => Name ?? "Неизвестно";
    public string Details => Connected
        ? $"{ClassName ?? "Класс неизвестен"}, {Level ?? 0} · {Area ?? "местоположение неизвестно"}"
        : "Не в сети";
}

public sealed record BridgeGuildDetail(
    long Id,
    string Realm,
    string Name,
    string? Motd,
    string? Info,
    int? TotalMembers,
    int? OnlineMembers,
    long? CapturedAt,
    long? BankMoney,
    long? BankCapturedAt)
{
    public IReadOnlyList<BridgeGuildRankRecord> Ranks { get; init; } = [];
    public IReadOnlyList<BridgeGuildMemberRecord> Members { get; init; } = [];
    public IReadOnlyList<BridgeGuildBankTabRecord> BankTabs { get; init; } = [];
    public IReadOnlyList<BridgeGuildEventRecord> Events { get; init; } = [];
    public IReadOnlyList<BridgeGuildBankEventRecord> BankEvents { get; init; } = [];

    public string BankMoneyText => FormatGuildMoney(BankMoney);
    public bool HasBankMoney => BankMoney is > 0;
    public string BankCapturedText => BankCapturedAt is > 0
        ? $"Банк обновлён {DateTimeOffset.FromUnixTimeSeconds(BankCapturedAt.Value).ToLocalTime():dd.MM.yyyy HH:mm}"
        : "Банк ещё не сканировался";

    private static string FormatGuildMoney(long? copper)
    {
        var value = Math.Max(0, copper ?? 0);
        return $"{value / 10000:N0} з. {(value / 100) % 100:00} с. {value % 100:00} м.";
    }
}

public sealed record BridgeGuildEventRecord(
    string? EventType, string? Player1, string? Player2, string? RankName,
    int? YearsAgo, int? MonthsAgo, int? DaysAgo, int? HoursAgo, long? OccurredAt)
{
    public string DisplayText => EventType switch
    {
        "invite" => $"{Player1 ?? "?"} приглашает {Player2 ?? "?"}",
        "join" => $"{Player1 ?? "?"} вступает в гильдию",
        "quit" => $"{Player1 ?? "?"} покидает гильдию",
        "promote" => $"{Player1 ?? "?"} повышает {Player2 ?? "?"} до {RankName ?? "?"}",
        "demote" => $"{Player1 ?? "?"} понижает {Player2 ?? "?"} до {RankName ?? "?"}",
        "remove" => $"{Player1 ?? "?"} исключает {Player2 ?? "?"}",
        _ => $"{Player1 ?? "?"} · {EventType ?? "событие"}"
    };

    public string OccurredAtText => BridgeGuildEventTime.FormatOccurredAt(OccurredAt);
}

public sealed record BridgeGuildBankEventRecord(
    string? Kind, string? TransactionType, string? PlayerName, int? TabIndex,
    string? ItemLink, int? Quantity, long? AmountCopper,
    int? YearsAgo, int? MonthsAgo, int? DaysAgo, int? HoursAgo, long? OccurredAt)
{
    public bool ShowDepositArrow => TransactionType is "deposit";

    public bool ShowWithdrawArrow => TransactionType is "withdraw" or "withdrawal";

    public bool IsItemEvent => Kind == "item";

    public int? ItemId => ParseItemId(ItemLink);

    public bool HasQuantity => IsItemEvent && Quantity is > 0;

    public string QuantityText => Quantity is > 0 ? $"×{Quantity}" : string.Empty;

    public string DescriptionText
    {
        get
        {
            var player = string.IsNullOrWhiteSpace(PlayerName) ? "Неизвестный" : PlayerName;
            if (Kind == "money")
            {
                var money = FormatGuildMoney(AmountCopper);
                return TransactionType switch
                {
                    "deposit" => $"{player} {money}",
                    "withdrawal" => $"{player} {money}",
                    "repair" => $"{player} оплачивает ремонт ({money})",
                    _ => $"{player} · {TransactionType ?? "операция"} · {money}"
                };
            }

            var itemName = ExtractItemName(ItemLink) ?? "предмет";
            return TransactionType switch
            {
                "deposit" or "withdraw" => $"{player} {itemName}",
                "move" => $"{player} перемещает {itemName}",
                _ => $"{player} · {TransactionType ?? "операция"} · {itemName}"
            };
        }
    }

    public string SummaryText => DescriptionText;

    public string DisplayText => DescriptionText;

    public string OccurredAtText => BridgeGuildEventTime.FormatOccurredAt(OccurredAt);

    private static string FormatGuildMoney(long? copper)
    {
        var value = Math.Max(0, copper ?? 0);
        return $"{value / 10000:N0} з. {(value / 100) % 100:00} с. {value % 100:00} м.";
    }

    private static string? ExtractItemName(string? link)
    {
        if (string.IsNullOrWhiteSpace(link)) return null;
        var start = link.IndexOf('[');
        var end = link.IndexOf(']');
        if (start >= 0 && end > start) return link[(start + 1)..end];
        return null;
    }

    private static int? ParseItemId(string? link)
    {
        if (string.IsNullOrWhiteSpace(link)) return null;
        var match = System.Text.RegularExpressions.Regex.Match(link, @"item:(\d+)");
        return match.Success && int.TryParse(match.Groups[1].Value, out var itemId)
            ? itemId
            : null;
    }
}

public sealed record BridgeGuildRankRecord(int Index, string? Name)
{
    public string DisplayName => Name ?? $"Ранг {Index + 1}";
}

public sealed record BridgeGuildMemberRecord(
    long Id,
    string? Name,
    string? Guid,
    string? RankName,
    int? RankIndex,
    int? Level,
    string? ClassName,
    string? ClassToken,
    string? Zone,
    string? Note,
    string? OfficerNote,
    bool Online,
    string? Status,
    int? AchievementPoints,
    int? AchievementRank,
    int? ReputationStanding,
    int? YearsOffline,
    int? MonthsOffline,
    int? DaysOffline,
    int? HoursOffline,
    bool IsOwnCharacter,
    IReadOnlyList<BridgeGuildProfessionRecord> Professions)
{
    public string DisplayName => Name ?? "Неизвестный персонаж";
    public string LastOnlineText
    {
        get
        {
            if (Online) return "В сети";
            if (YearsOffline > 0) return $"{YearsOffline} г. назад";
            if (MonthsOffline > 0) return $"{MonthsOffline} мес. назад";
            if (DaysOffline > 0) return $"{DaysOffline} дн. назад";
            if (HoursOffline is not null) return $"{HoursOffline} ч. назад";
            return "Не в сети";
        }
    }
}

public sealed record BridgeGuildProfessionRecord(
    int? SkillLine,
    string? Name,
    string? Icon,
    int? SkillLevel,
    int? MaxSkillLevel,
    int? NumAbilities)
{
    public string DisplayName => Name ?? $"Профессия #{SkillLine}";
    public string SkillText => SkillLevel is null
        ? "Уровень неизвестен"
        : $"{SkillLevel}/{MaxSkillLevel ?? 0}";
}

public sealed record BridgeGuildBankTabRecord(
    long Id,
    int Index,
    string? Name,
    string? Icon,
    bool IsViewable,
    bool CanDeposit,
    int? RemainingWithdrawals,
    IReadOnlyList<BridgeGuildBankItemRecord> Items)
{
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? $"Сейф {Index}" : Name;
    public int ItemCount => Items.Sum(item => item.Quantity);
}

public sealed record BridgeGuildBankItemRecord(
    int? Slot,
    int? ItemId,
    int Quantity,
    int? ItemLevel,
    int? Quality,
    string? Name,
    string? ItemLink,
    string? TextureName,
    IReadOnlyList<string> TooltipLines)
{
    public string DisplayName => Name ?? $"Предмет #{ItemId}";
    public string QuantityText => $"×{Quantity}";
    public string TooltipText => TooltipLines.Count > 0
        ? string.Join(Environment.NewLine, TooltipLines)
        : DisplayName;
}

public sealed record BridgeSearchSuggestion(
    string Kind,
    string Value,
    string? Detail,
    long? ReferenceId,
    string? Realm,
    string? GuildName,
    string? IconName)
{
    public string DisplayText => string.IsNullOrWhiteSpace(Detail)
        ? Value
        : $"{Value} · {Detail}";
}

public sealed record BridgeSearchResult(
    string Query,
    IReadOnlyList<BridgeSearchCharacter> Characters,
    IReadOnlyList<BridgeSearchItem> Items);

public sealed record BridgeSearchCharacter(
    string Kind,
    long Id,
    string Name,
    string? Realm,
    string? GuildName,
    string? ClassName,
    int? Level)
{
    public bool IsPlayer => Kind == "player";
    public string Details => IsPlayer
        ? $"Ваш персонаж · {Realm} · уровень {Level ?? 0} · {ClassName}"
        : $"Гильдия <{GuildName}> · уровень {Level ?? 0} · {ClassName}";
}

public sealed record BridgeSearchItem(
    string Name,
    int? ItemId,
    int Quantity,
    int? Quality,
    string? TextureName,
    string LocationKind,
    string? OwnerName,
    string? Realm,
    string? GuildName,
    string? TabName,
    int? Bag,
    int? Slot)
{
    public string LocationText => LocationKind switch
    {
        "inventory" => $"Инвентарь персонажа {OwnerName}",
        "bank" => $"Банк персонажа {OwnerName}",
        "equipment" => $"Экипировка персонажа {OwnerName}",
        "guild-bank" => $"Банк гильдии <{GuildName}> · {TabName ?? "сейф"}",
        _ => LocationKind
    };
    public string PositionText => LocationKind == "guild-bank"
        ? $"Ячейка {Slot}"
        : Bag is null ? $"Ячейка {Slot}" : $"Сумка {Bag}, ячейка {Slot}";
}

internal static class SqliteReaderExtensions
{
    public static string? GetNullableString(this SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    public static int? GetNullableInt32(this SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetInt32(ordinal);
    public static long? GetNullableInt64(this SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);
}
