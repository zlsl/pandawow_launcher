using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using PandaWOW.Launcher.Diagnostics;

namespace PandaWOW.Launcher.Bridge;

internal sealed class BridgeSavedVariablesScanner(string databasePath)
{
    private const string SavedVariablesRelativePath = "WTF/Account";
    private const string SavedVariablesFileName = "pandawow_bridge.lua";

    public BridgeScanResult Scan(string gameDirectory)
    {
        var accountRoot = Path.Combine(
            Path.GetFullPath(gameDirectory),
            SavedVariablesRelativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!Directory.Exists(accountRoot))
        {
            return new BridgeScanResult(0, 0, 0, 0);
        }

        Directory.CreateDirectory(
            Path.GetDirectoryName(databasePath) ?? AppContext.BaseDirectory);
        using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Shared,
                ForeignKeys = true
            }.ToString());
        connection.Open();
        CreateSchema(connection);

        var files = Directory.EnumerateDirectories(accountRoot)
            .Select(accountDirectory => Path.Combine(
                accountDirectory,
                "SavedVariables",
                SavedVariablesFileName))
            .Where(File.Exists)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var imported = 0;
        var failed = 0;
        var characters = 0;
        foreach (var file in files)
        {
            try
            {
                characters += ImportFile(connection, accountRoot, file);
                imported++;
            }
            catch (Exception error)
            {
                failed++;
                LauncherLog.Error(
                    "Bridge",
                    $"Could not import SavedVariables file {file}.",
                    error);
                RecordFailure(connection, file, error.Message);
            }
        }

        return new BridgeScanResult(files.Length, imported, failed, characters);
    }

    private static int ImportFile(
        SqliteConnection connection,
        string accountRoot,
        string filePath)
    {
        var json = LuaSavedVariableReader.ReadPayload(filePath);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var schemaVersion = root.GetInt32OrDefault("schemaVersion");
        if (schemaVersion != 1)
        {
            throw new InvalidDataException(
                $"Unsupported bridge schema version: {schemaVersion}.");
        }

        var accountKey = GetAccountKey(accountRoot, filePath);
        var source = new FileInfo(filePath);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));

        using var transaction = connection.BeginTransaction();
        var accountId = UpsertAccount(
            connection,
            transaction,
            accountKey,
            filePath,
            source.LastWriteTimeUtc);

        var imported = 0;
        if (root.TryGetProperty("characters", out var characters)
            && characters.ValueKind == JsonValueKind.Array)
        {
            foreach (var character in characters.EnumerateArray())
            {
                ImportCharacter(connection, transaction, accountId, character);
                imported++;
            }
        }

        ReplaceCalendarEvents(connection, transaction, accountId, root);
        var importedPvpEventIds = ImportPvpEvents(
            connection,
            transaction,
            accountId,
            root);
        RecordImport(
            connection,
            transaction,
            filePath,
            accountId,
            source.Length,
            source.LastWriteTimeUtc,
            hash,
            imported);
        ImportNotes(connection, transaction, accountId, filePath);
        transaction.Commit();
        TryClearImportedPvpEvents(filePath, importedPvpEventIds);
        return imported;
    }

    private static HashSet<string> ImportPvpEvents(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId,
        JsonElement root)
    {
        var importedIds = new HashSet<string>(StringComparer.Ordinal);
        if (!root.TryGetProperty("pvpEvents", out var events)
            || events.ValueKind != JsonValueKind.Array)
        {
            return importedIds;
        }

        foreach (var entry in events.EnumerateArray())
        {
            var eventId = entry.GetStringOrEmpty("eventId").Trim();
            var kind = entry.GetStringOrEmpty("kind").Trim();
            var ownerGuid = entry.GetStringOrEmpty("ownerGuid").Trim();
            var realm = entry.GetStringOrEmpty("ownerRealm").Trim();
            var name = entry.GetStringOrEmpty("ownerName").Trim();
            var occurredAt = entry.GetNullableInt64("occurredAt");
            if (eventId.Length == 0
                || kind is not ("kill" or "attacked" or "death")
                || occurredAt is null
                || (ownerGuid.Length == 0 && (realm.Length == 0 || name.Length == 0)))
            {
                continue;
            }

            var characterId = ResolveCharacterId(
                connection,
                transaction,
                accountId,
                ownerGuid.Length > 0 ? ownerGuid : null,
                realm,
                name);
            if (characterId is null)
            {
                continue;
            }

            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                """
                INSERT OR IGNORE INTO bridge_pvp_events(
                    character_id, event_id, kind, occurred_at,
                    opponent_guid, opponent_name, opponent_class_name,
                    opponent_class_token, opponent_race_name, opponent_sex,
                    zone_text, sub_zone_text, map_name, map_area_id,
                    position_x, position_y, instance_name, instance_type,
                    payload_json)
                VALUES(
                    $characterId, $eventId, $kind, $occurredAt,
                    $opponentGuid, $opponentName, $opponentClassName,
                    $opponentClassToken, $opponentRaceName, $opponentSex,
                    $zoneText, $subZoneText, $mapName, $mapAreaId,
                    $positionX, $positionY, $instanceName, $instanceType,
                    $payloadJson);
                """;
            command.Parameters.AddWithValue("$characterId", characterId.Value);
            command.Parameters.AddWithValue("$eventId", eventId);
            command.Parameters.AddWithValue("$kind", kind);
            command.Parameters.AddWithValue("$occurredAt", occurredAt.Value);
            command.AddNullable("$opponentGuid", entry.GetNullableString("opponentGuid"));
            command.AddNullable("$opponentName", entry.GetNullableString("opponentName"));
            command.AddNullable("$opponentClassName", entry.GetNullableString("opponentClassName"));
            command.AddNullable("$opponentClassToken", entry.GetNullableString("opponentClassToken"));
            command.AddNullable("$opponentRaceName", entry.GetNullableString("opponentRaceName"));
            command.AddNullable("$opponentSex", entry.GetNullableInt64("opponentSex"));
            command.AddNullable("$zoneText", entry.GetNullableString("zoneText"));
            command.AddNullable("$subZoneText", entry.GetNullableString("subZoneText"));
            command.AddNullable("$mapName", entry.GetNullableString("mapName"));
            command.AddNullable("$mapAreaId", entry.GetNullableInt64("mapAreaId"));
            command.AddNullable("$positionX", entry.GetNullableDouble("x"));
            command.AddNullable("$positionY", entry.GetNullableDouble("y"));
            command.AddNullable("$instanceName", entry.GetNullableString("instanceName"));
            command.AddNullable("$instanceType", entry.GetNullableString("instanceType"));
            command.Parameters.AddWithValue("$payloadJson", entry.GetRawText());
            command.ExecuteNonQuery();
            importedIds.Add(eventId);
        }

        return importedIds;
    }

    private static long? ResolveCharacterId(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId,
        string? guid,
        string realm,
        string name)
    {
        if (!string.IsNullOrWhiteSpace(guid))
        {
            using var guidCommand = connection.CreateCommand();
            guidCommand.Transaction = transaction;
            guidCommand.CommandText =
                """
                SELECT id
                FROM bridge_characters
                WHERE account_id = $accountId
                  AND guid = $guid;
                """;
            guidCommand.Parameters.AddWithValue("$accountId", accountId);
            guidCommand.Parameters.AddWithValue("$guid", guid);
            if (guidCommand.ExecuteScalar() is long guidId)
            {
                return guidId;
            }
        }

        if (string.IsNullOrWhiteSpace(realm) || string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            SELECT id
            FROM bridge_characters
            WHERE account_id = $accountId
              AND realm = $realm COLLATE NOCASE
              AND name = $name COLLATE NOCASE;
            """;
        command.Parameters.AddWithValue("$accountId", accountId);
        command.Parameters.AddWithValue("$realm", realm);
        command.Parameters.AddWithValue("$name", name);
        return command.ExecuteScalar() is long id ? id : null;
    }

    private static void TryClearImportedPvpEvents(
        string filePath,
        IReadOnlySet<string> importedIds)
    {
        if (importedIds.Count == 0 || GameProcessGuard.IsGameRunning())
        {
            return;
        }

        try
        {
            var currentJson = LuaSavedVariableReader.ReadPayload(filePath);
            var (cleanedJson, removed) = RemovePvpEvents(currentJson, importedIds);
            if (removed == 0)
            {
                return;
            }

            LuaSavedVariableWriter.WritePayload(filePath, cleanedJson);
            LauncherLog.Info(
                "Bridge",
                $"Cleared {removed} imported PvP event(s) from {filePath}.");
        }
        catch (Exception error)
        {
            LauncherLog.Error(
                "Bridge",
                $"Could not clear imported PvP events from {filePath}.",
                error);
        }
    }

    private static (string Json, int Removed) RemovePvpEvents(
        string json,
        IReadOnlySet<string> importedIds)
    {
        using var document = JsonDocument.Parse(json);
        using var stream = new MemoryStream();
        using var writer = new Utf8JsonWriter(stream);
        var removed = 0;
        writer.WriteStartObject();
        foreach (var property in document.RootElement.EnumerateObject())
        {
            writer.WritePropertyName(property.Name);
            if (!property.NameEquals("pvpEvents")
                || property.Value.ValueKind != JsonValueKind.Array)
            {
                property.Value.WriteTo(writer);
                continue;
            }

            writer.WriteStartArray();
            foreach (var entry in property.Value.EnumerateArray())
            {
                var eventId = entry.GetNullableString("eventId");
                if (eventId is not null && importedIds.Contains(eventId))
                {
                    removed++;
                    continue;
                }
                entry.WriteTo(writer);
            }
            writer.WriteEndArray();
        }
        writer.WriteEndObject();
        writer.Flush();
        return (Encoding.UTF8.GetString(stream.ToArray()), removed);
    }

    private static void ReplaceCalendarEvents(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId,
        JsonElement root)
    {
        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText =
                "DELETE FROM bridge_calendar_events WHERE account_id = $accountId;";
            delete.Parameters.AddWithValue("$accountId", accountId);
            delete.ExecuteNonQuery();
        }

        if (!root.TryGetProperty("calendarEvents", out var events)
            || events.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var calendarEvent in events.EnumerateArray())
        {
            var title = calendarEvent.GetStringOrEmpty("title").Trim();
            var startAt = calendarEvent.GetNullableInt64("startAt");
            var endAt = calendarEvent.GetNullableInt64("endAt");
            if (title.Length == 0 || startAt is null || endAt is null)
            {
                continue;
            }

            var eventKey = string.Join(
                '\u001f',
                title,
                startAt.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                endAt.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                calendarEvent.GetStringOrEmpty("calendarType"),
                calendarEvent.GetStringOrEmpty("eventType"));
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                """
                INSERT INTO bridge_calendar_events(
                    account_id, event_key, title, description,
                    calendar_type, event_type, texture,
                    starts_at, ends_at, captured_at, payload_json)
                VALUES(
                    $accountId, $eventKey, $title, $description,
                    $calendarType, $eventType, $texture,
                    $startsAt, $endsAt, $capturedAt, $payloadJson);
                """;
            command.Parameters.AddWithValue("$accountId", accountId);
            command.Parameters.AddWithValue("$eventKey", eventKey);
            command.Parameters.AddWithValue("$title", title);
            command.AddNullable("$description", calendarEvent.GetNullableString("description"));
            command.AddNullable("$calendarType", calendarEvent.GetNullableString("calendarType"));
            command.AddNullable("$eventType", calendarEvent.GetNullableString("eventType"));
            command.AddNullable("$texture", calendarEvent.GetNullableString("texture"));
            command.Parameters.AddWithValue("$startsAt", startAt.Value);
            command.Parameters.AddWithValue("$endsAt", endAt.Value);
            command.AddNullable(
                "$capturedAt",
                calendarEvent.GetNullableInt64("capturedAt")
                ?? root.GetNullableInt64("calendarCapturedAt"));
            command.Parameters.AddWithValue("$payloadJson", calendarEvent.GetRawText());
            command.ExecuteNonQuery();
        }
    }

    private static void ImportNotes(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId,
        string filePath)
    {
        try
        {
            var notesJson = LuaSavedVariableReader.TryReadNotes(filePath);
            if (string.IsNullOrWhiteSpace(notesJson))
            {
                return;
            }

            var filePayload = BridgeNotesJson.Parse(notesJson);
            BridgeNotesPayloadNormalizer.Normalize(filePayload);
            var existing = ReadAccountNotesPayload(connection, transaction, accountId);
            var merged = BridgeNotesMerger.Merge(existing, filePayload);
            if (!HasAnyNotes(merged) && HasAnyNotes(existing))
            {
                LauncherLog.Warning(
                    "Bridge",
                    $"Skipped notes import from {filePath}: parsed payload is empty.");
                return;
            }

            WriteAccountNotesPayload(connection, transaction, accountId, merged);
        }
        catch (Exception error)
        {
            LauncherLog.Warning(
                "Bridge",
                $"Could not import notes from {filePath}: {error.Message}");
        }
    }

    private static BridgeNotesPayload ReadAccountNotesPayload(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            SELECT scope, character_realm, character_name,
                   note_id, title, body, updated_at, deleted
            FROM bridge_notes
            WHERE account_id = $accountId;
            """;
        command.Parameters.AddWithValue("$accountId", accountId);
        using var reader = command.ExecuteReader();

        var payload = BridgeNotesMerger.CreateEmpty();
        var characterBuckets = new Dictionary<string, BridgeNotesCollection>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
        {
            var scope = reader.GetString(0);
            var realm = BridgeNotesTextNormalizer.Normalize(reader.GetString(1));
            var name = BridgeNotesTextNormalizer.Normalize(reader.GetString(2));
            var note = new BridgeNoteRecord
            {
                Id = reader.GetString(3),
                Title = BridgeNotesTextNormalizer.Normalize(reader.GetString(4)),
                Body = BridgeNotesTextNormalizer.Normalize(reader.GetString(5)),
                UpdatedAt = reader.GetInt64(6),
                Deleted = reader.GetInt64(7) != 0
            };

            if (scope == "general")
            {
                payload.GeneralNotes.Notes.Add(note);
                payload.GeneralNotes.UpdatedAt = Math.Max(payload.GeneralNotes.UpdatedAt, note.UpdatedAt);
                continue;
            }

            var key = BridgeNotesCharacterKey.Format(realm, name);
            if (!characterBuckets.TryGetValue(key, out var collection))
            {
                collection = new BridgeNotesCollection();
                characterBuckets[key] = collection;
            }

            collection.Notes.Add(note);
            collection.UpdatedAt = Math.Max(collection.UpdatedAt, note.UpdatedAt);
        }

        payload.CharacterNotes = characterBuckets;
        payload.UpdatedAt = Math.Max(
            payload.GeneralNotes.UpdatedAt,
            characterBuckets.Values.Select(collection => collection.UpdatedAt).DefaultIfEmpty(0).Max());
        return payload;
    }

    private static void WriteAccountNotesPayload(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId,
        BridgeNotesPayload payload)
    {
        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM bridge_notes WHERE account_id = $accountId;";
            delete.Parameters.AddWithValue("$accountId", accountId);
            delete.ExecuteNonQuery();
        }

        foreach (var (key, collection) in payload.CharacterNotes)
        {
            var (realm, name) = BridgeNotesCharacterKey.Parse(key);
            foreach (var note in collection.Notes)
            {
                UpsertNoteRow(
                    connection,
                    transaction,
                    accountId,
                    "character",
                    realm,
                    name,
                    note);
            }
        }

        foreach (var note in payload.GeneralNotes.Notes)
        {
            UpsertNoteRow(
                connection,
                transaction,
                accountId,
                "general",
                string.Empty,
                string.Empty,
                note);
        }
    }

    private static void UpsertNoteRow(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId,
        string scope,
        string realm,
        string name,
        BridgeNoteRecord note)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            INSERT INTO bridge_notes(
                account_id, scope, character_realm, character_name,
                note_id, title, body, updated_at, deleted)
            VALUES (
                $accountId, $scope, $realm, $name,
                $noteId, $title, $body, $updatedAt, $deleted);
            """;
        command.Parameters.AddWithValue("$accountId", accountId);
        command.Parameters.AddWithValue("$scope", scope);
        command.Parameters.AddWithValue("$realm", (realm ?? string.Empty).Trim());
        command.Parameters.AddWithValue("$name", (name ?? string.Empty).Trim());
        command.Parameters.AddWithValue("$noteId", note.Id);
        command.Parameters.AddWithValue("$title", note.Title);
        command.Parameters.AddWithValue("$body", note.Body);
        command.Parameters.AddWithValue("$updatedAt", note.UpdatedAt);
        command.Parameters.AddWithValue("$deleted", note.Deleted ? 1 : 0);
        command.ExecuteNonQuery();
    }

    private static bool HasAnyNotes(BridgeNotesPayload payload)
    {
        if (payload.GeneralNotes.Notes.Any(note => !note.Deleted))
        {
            return true;
        }

        foreach (var collection in payload.CharacterNotes.Values)
        {
            if (collection.Notes.Any(note => !note.Deleted))
            {
                return true;
            }
        }

        return false;
    }

    private static long UpsertAccount(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string accountKey,
        string sourcePath,
        DateTime sourceModifiedUtc)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            INSERT INTO bridge_accounts(account_key, source_path, source_modified_utc, imported_utc)
            VALUES ($accountKey, $sourcePath, $sourceModifiedUtc, $importedUtc)
            ON CONFLICT(account_key) DO UPDATE SET
                source_path = excluded.source_path,
                source_modified_utc = excluded.source_modified_utc,
                imported_utc = excluded.imported_utc
            RETURNING id;
            """;
        command.Parameters.AddWithValue("$accountKey", accountKey);
        command.Parameters.AddWithValue("$sourcePath", sourcePath);
        command.Parameters.AddWithValue(
            "$sourceModifiedUtc",
            sourceModifiedUtc.ToString("O"));
        command.Parameters.AddWithValue("$importedUtc", DateTime.UtcNow.ToString("O"));
        return (long)(command.ExecuteScalar()
                      ?? throw new InvalidOperationException("Account upsert returned no id."));
    }

    private static void ImportCharacter(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId,
        JsonElement character)
    {
        var realm = character.GetStringOrEmpty("realm");
        var name = character.GetStringOrEmpty("name");
        if (string.IsNullOrWhiteSpace(realm) || string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidDataException("Character realm or name is empty.");
        }

        long characterId;
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText =
                """
                INSERT INTO bridge_characters(
                    account_id, realm, name, guid, class_name, class_token,
                    race_name, race_token, sex, level, faction, guild_name,
                    guild_rank_name, guild_rank_index, money,
                    total_time_played, level_time_played,
                    specialization_id, specialization_name, captured_at,
                    imported_utc, payload_json)
                VALUES (
                    $accountId, $realm, $name, $guid, $className, $classToken,
                    $raceName, $raceToken, $sex, $level, $faction, $guildName,
                    $guildRankName, $guildRankIndex, $money,
                    $totalTimePlayed, $levelTimePlayed,
                    $specializationId, $specializationName, $capturedAt,
                    $importedUtc, $payloadJson)
                ON CONFLICT(account_id, realm, name) DO UPDATE SET
                    guid = excluded.guid,
                    class_name = excluded.class_name,
                    class_token = excluded.class_token,
                    race_name = excluded.race_name,
                    race_token = excluded.race_token,
                    sex = excluded.sex,
                    level = excluded.level,
                    faction = excluded.faction,
                    guild_name = excluded.guild_name,
                    guild_rank_name = excluded.guild_rank_name,
                    guild_rank_index = excluded.guild_rank_index,
                    money = excluded.money,
                    total_time_played = excluded.total_time_played,
                    level_time_played = excluded.level_time_played,
                    specialization_id = excluded.specialization_id,
                    specialization_name = excluded.specialization_name,
                    captured_at = excluded.captured_at,
                    imported_utc = excluded.imported_utc,
                    payload_json = excluded.payload_json
                RETURNING id;
                """;
            command.Parameters.AddWithValue("$accountId", accountId);
            command.Parameters.AddWithValue("$realm", realm);
            command.Parameters.AddWithValue("$name", name);
            command.AddNullable("$guid", character.GetNullableString("guid"));
            command.AddNullable("$className", character.GetNullableString("className"));
            command.AddNullable("$classToken", character.GetNullableString("classToken"));
            command.AddNullable("$raceName", character.GetNullableString("raceName"));
            command.AddNullable("$raceToken", character.GetNullableString("raceToken"));
            command.AddNullable("$sex", character.GetNullableInt64("sex"));
            command.AddNullable("$level", character.GetNullableInt64("level"));
            command.AddNullable("$faction", character.GetNullableString("faction"));
            command.AddNullable("$guildName", character.GetNullableString("guildName"));
            command.AddNullable("$guildRankName", character.GetNullableString("guildRankName"));
            command.AddNullable("$guildRankIndex", character.GetNullableInt64("guildRankIndex"));
            command.AddNullable("$money", character.GetNullableInt64("money"));
            command.AddNullable(
                "$totalTimePlayed",
                character.GetNullableInt64("totalTimePlayed"));
            command.AddNullable(
                "$levelTimePlayed",
                character.GetNullableInt64("levelTimePlayed"));
            command.AddNullable(
                "$specializationId",
                character.GetNullableInt64("specializationId"));
            command.AddNullable(
                "$specializationName",
                character.GetNullableString("specializationName"));
            command.AddNullable("$capturedAt", character.GetNullableInt64("capturedAt"));
            command.Parameters.AddWithValue("$importedUtc", DateTime.UtcNow.ToString("O"));
            command.Parameters.AddWithValue("$payloadJson", character.GetRawText());
            characterId = (long)(command.ExecuteScalar()
                                 ?? throw new InvalidOperationException(
                                     "Character upsert returned no id."));
        }

        ReplaceItems(connection, transaction, characterId, character, "equipment");
        ReplaceItems(connection, transaction, characterId, character, "inventory");
        if (character.TryGetProperty("bank", out var bank)
            && bank.ValueKind == JsonValueKind.Array)
        {
            ReplaceItems(connection, transaction, characterId, character, "bank");
            UpdateBankCapturedAt(connection, transaction, characterId, character);
        }
        ReplaceTalents(connection, transaction, characterId, character);
        ReplaceGlyphs(connection, transaction, characterId, character);
        ReplaceSocial(connection, transaction, characterId, character, "friends", "friend");
        ReplaceSocial(connection, transaction, characterId, character, "ignores", "ignore");
        ReplaceQuests(connection, transaction, characterId, character);
        ImportGuild(connection, transaction, character);
        ImportGuildBank(connection, transaction, character);
    }

    private static void ImportGuildEvents(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long guildId,
        JsonElement guild)
    {
        if (!guild.TryGetProperty("events", out var events)
            || events.ValueKind != JsonValueKind.Array) return;
        foreach (var entry in events.EnumerateArray())
        {
            var eventKey = entry.GetNullableString("eventKey");
            if (string.IsNullOrWhiteSpace(eventKey)) continue;
            var capturedAt = entry.GetNullableInt64("capturedAt");
            var yearsAgo = entry.GetNullableInt64("yearsAgo");
            var monthsAgo = entry.GetNullableInt64("monthsAgo");
            var daysAgo = entry.GetNullableInt64("daysAgo");
            var hoursAgo = entry.GetNullableInt64("hoursAgo");
            var occurredAt = BridgeGuildEventTime.EstimateOccurredAt(
                capturedAt, yearsAgo, monthsAgo, daysAgo, hoursAgo);
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                """
                INSERT OR IGNORE INTO bridge_guild_events(
                    guild_id, event_key, event_type, player1, player2, rank_name,
                    years_ago, months_ago, days_ago, hours_ago,
                    first_seen_at, occurred_at, payload_json)
                VALUES (
                    $guildId, $eventKey, $eventType, $player1, $player2, $rankName,
                    $yearsAgo, $monthsAgo, $daysAgo, $hoursAgo,
                    $firstSeenAt, $occurredAt, $payloadJson);
                """;
            command.Parameters.AddWithValue("$guildId", guildId);
            command.Parameters.AddWithValue("$eventKey", eventKey);
            command.AddNullable("$eventType", entry.GetNullableString("eventType"));
            command.AddNullable("$player1", entry.GetNullableString("player1"));
            command.AddNullable("$player2", entry.GetNullableString("player2"));
            command.AddNullable("$rankName", entry.GetNullableString("rank"));
            command.AddNullable("$yearsAgo", yearsAgo);
            command.AddNullable("$monthsAgo", monthsAgo);
            command.AddNullable("$daysAgo", daysAgo);
            command.AddNullable("$hoursAgo", hoursAgo);
            command.AddNullable("$firstSeenAt", capturedAt);
            command.AddNullable("$occurredAt", occurredAt);
            command.Parameters.AddWithValue("$payloadJson", entry.GetRawText());
            command.ExecuteNonQuery();
        }
    }

    private static void ImportGuildBankEvents(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long guildId,
        JsonElement bank)
    {
        if (!bank.TryGetProperty("events", out var events)
            || events.ValueKind != JsonValueKind.Array) return;
        foreach (var entry in events.EnumerateArray())
        {
            var transactionType = entry.GetNullableString("transactionType");
            if (string.Equals(transactionType, "depositSummary", StringComparison.OrdinalIgnoreCase))
                continue;
            var eventKey = entry.GetNullableString("eventKey");
            if (string.IsNullOrWhiteSpace(eventKey)) continue;
            var capturedAt = entry.GetNullableInt64("capturedAt");
            var yearsAgo = entry.GetNullableInt64("yearsAgo");
            var monthsAgo = entry.GetNullableInt64("monthsAgo");
            var daysAgo = entry.GetNullableInt64("daysAgo");
            var hoursAgo = entry.GetNullableInt64("hoursAgo");
            var occurredAt = BridgeGuildEventTime.EstimateOccurredAt(
                capturedAt, yearsAgo, monthsAgo, daysAgo, hoursAgo);
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                """
                INSERT OR IGNORE INTO bridge_guild_bank_events(
                    guild_id, event_key, kind, transaction_type, player_name,
                    tab_index, item_link, quantity, amount_copper,
                    years_ago, months_ago, days_ago, hours_ago,
                    first_seen_at, occurred_at, payload_json)
                VALUES (
                    $guildId, $eventKey, $kind, $transactionType, $playerName,
                    $tabIndex, $itemLink, $quantity, $amountCopper,
                    $yearsAgo, $monthsAgo, $daysAgo, $hoursAgo,
                    $firstSeenAt, $occurredAt, $payloadJson);
                """;
            command.Parameters.AddWithValue("$guildId", guildId);
            command.Parameters.AddWithValue("$eventKey", eventKey);
            command.AddNullable("$kind", entry.GetNullableString("kind"));
            command.AddNullable("$transactionType", transactionType);
            command.AddNullable("$playerName", entry.GetNullableString("playerName"));
            command.AddNullable("$tabIndex", entry.GetNullableInt64("tab"));
            command.AddNullable("$itemLink", entry.GetNullableString("itemLink"));
            command.AddNullable("$quantity", entry.GetNullableInt64("count"));
            command.AddNullable("$amountCopper", entry.GetNullableInt64("amountCopper"));
            command.AddNullable("$yearsAgo", yearsAgo);
            command.AddNullable("$monthsAgo", monthsAgo);
            command.AddNullable("$daysAgo", daysAgo);
            command.AddNullable("$hoursAgo", hoursAgo);
            command.AddNullable("$firstSeenAt", capturedAt);
            command.AddNullable("$occurredAt", occurredAt);
            command.Parameters.AddWithValue("$payloadJson", entry.GetRawText());
            command.ExecuteNonQuery();
        }
    }

    private static void ImportGuildBank(
        SqliteConnection connection,
        SqliteTransaction transaction,
        JsonElement character)
    {
        if (!character.TryGetProperty("guildBank", out var bank)
            || bank.ValueKind != JsonValueKind.Object) return;
        var guildName = bank.GetStringOrEmpty("guildName");
        var realm = bank.GetStringOrEmpty("realm");
        if (string.IsNullOrWhiteSpace(guildName) || string.IsNullOrWhiteSpace(realm)) return;

        var guildId = EnsureGuildId(
            connection,
            transaction,
            realm,
            guildName,
            bank.GetNullableInt64("capturedAt"),
            bank.GetRawText());

        using (var updateGuild = connection.CreateCommand())
        {
            updateGuild.Transaction = transaction;
            updateGuild.CommandText =
                "UPDATE bridge_guilds SET bank_money=$money, bank_captured_at=$capturedAt "
                + "WHERE id=$guildId;";
            updateGuild.AddNullable("$money", bank.GetNullableInt64("money"));
            updateGuild.AddNullable("$capturedAt", bank.GetNullableInt64("capturedAt"));
            updateGuild.Parameters.AddWithValue("$guildId", guildId);
            updateGuild.ExecuteNonQuery();
        }

        if (bank.TryGetProperty("tabs", out var tabs)
            && tabs.ValueKind == JsonValueKind.Array)
        {
        foreach (var tab in tabs.EnumerateArray())
        {
            var tabIndex = tab.GetNullableInt64("index");
            if (tabIndex is null) continue;
            long tabId;
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    """
                    INSERT INTO bridge_guild_bank_tabs(
                        guild_id, tab_index, name, icon, is_viewable,
                        can_deposit, num_withdrawals, remaining_withdrawals,
                        payload_json)
                    VALUES (
                        $guildId, $tabIndex, $name, $icon, $isViewable,
                        $canDeposit, $numWithdrawals, $remainingWithdrawals,
                        $payloadJson)
                    ON CONFLICT(guild_id, tab_index) DO UPDATE SET
                        name=excluded.name, icon=excluded.icon,
                        is_viewable=excluded.is_viewable,
                        can_deposit=excluded.can_deposit,
                        num_withdrawals=excluded.num_withdrawals,
                        remaining_withdrawals=excluded.remaining_withdrawals,
                        payload_json=excluded.payload_json
                    RETURNING id;
                    """;
                command.Parameters.AddWithValue("$guildId", guildId);
                command.Parameters.AddWithValue("$tabIndex", tabIndex.Value);
                command.AddNullable("$name", tab.GetNullableString("name"));
                command.AddNullable("$icon", tab.GetNullableString("icon"));
                command.Parameters.AddWithValue(
                    "$isViewable", tab.GetBooleanOrDefault("isViewable") ? 1 : 0);
                command.Parameters.AddWithValue(
                    "$canDeposit", tab.GetBooleanOrDefault("canDeposit") ? 1 : 0);
                command.AddNullable(
                    "$numWithdrawals", tab.GetNullableInt64("numWithdrawals"));
                command.AddNullable(
                    "$remainingWithdrawals", tab.GetNullableInt64("remainingWithdrawals"));
                command.Parameters.AddWithValue("$payloadJson", tab.GetRawText());
                tabId = Convert.ToInt64(command.ExecuteScalar());
            }

            if (!tab.GetBooleanOrDefault("isViewable")) continue;
            using (var delete = connection.CreateCommand())
            {
                delete.Transaction = transaction;
                delete.CommandText =
                    "DELETE FROM bridge_guild_bank_items WHERE tab_id=$tabId;";
                delete.Parameters.AddWithValue("$tabId", tabId);
                delete.ExecuteNonQuery();
            }
            if (!tab.TryGetProperty("items", out var items)
                || items.ValueKind != JsonValueKind.Array) continue;
            foreach (var item in items.EnumerateArray())
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText =
                    """
                    INSERT INTO bridge_guild_bank_items(
                        tab_id, slot, item_id, quantity, item_level, quality,
                        name, item_link, payload_json)
                    VALUES (
                        $tabId, $slot, $itemId, $quantity, $itemLevel, $quality,
                        $name, $itemLink, $payloadJson);
                    """;
                command.Parameters.AddWithValue("$tabId", tabId);
                command.AddNullable("$slot", item.GetNullableInt64("slot"));
                command.AddNullable("$itemId", item.GetNullableInt64("itemId"));
                command.AddNullable("$quantity", item.GetNullableInt64("count"));
                command.AddNullable("$itemLevel", item.GetNullableInt64("itemLevel"));
                command.AddNullable("$quality", item.GetNullableInt64("quality"));
                command.AddNullable("$name", item.GetNullableString("name"));
                command.AddNullable("$itemLink", item.GetNullableString("link"));
                command.Parameters.AddWithValue("$payloadJson", item.GetRawText());
                command.ExecuteNonQuery();
            }
        }
        }

        ImportGuildBankEvents(connection, transaction, guildId, bank);
    }

    private static long EnsureGuildId(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string realm,
        string name,
        long? capturedAt,
        string payloadJson)
    {
        using (var findGuild = connection.CreateCommand())
        {
            findGuild.Transaction = transaction;
            findGuild.CommandText =
                "SELECT id FROM bridge_guilds WHERE realm=$realm COLLATE NOCASE "
                + "AND name=$name COLLATE NOCASE;";
            findGuild.Parameters.AddWithValue("$realm", realm);
            findGuild.Parameters.AddWithValue("$name", name);
            var existing = findGuild.ExecuteScalar();
            if (existing is not null)
            {
                return Convert.ToInt64(existing);
            }
        }

        using (var insertGuild = connection.CreateCommand())
        {
            insertGuild.Transaction = transaction;
            insertGuild.CommandText =
                """
                INSERT INTO bridge_guilds(
                    realm, name, captured_at, imported_utc, payload_json)
                VALUES ($realm, $name, $capturedAt, $importedUtc, $payloadJson)
                ON CONFLICT(realm, name) DO NOTHING
                RETURNING id;
                """;
            insertGuild.Parameters.AddWithValue("$realm", realm);
            insertGuild.Parameters.AddWithValue("$name", name);
            insertGuild.AddNullable("$capturedAt", capturedAt);
            insertGuild.Parameters.AddWithValue(
                "$importedUtc",
                DateTime.UtcNow.ToString("O"));
            insertGuild.Parameters.AddWithValue("$payloadJson", payloadJson);
            var inserted = insertGuild.ExecuteScalar();
            if (inserted is not null)
            {
                return Convert.ToInt64(inserted);
            }
        }

        using var findAgain = connection.CreateCommand();
        findAgain.Transaction = transaction;
        findAgain.CommandText =
            "SELECT id FROM bridge_guilds WHERE realm=$realm COLLATE NOCASE "
            + "AND name=$name COLLATE NOCASE;";
        findAgain.Parameters.AddWithValue("$realm", realm);
        findAgain.Parameters.AddWithValue("$name", name);
        return Convert.ToInt64(findAgain.ExecuteScalar()
                               ?? throw new InvalidOperationException(
                                   "Guild upsert returned no id."));
    }

    private static void ImportGuild(
        SqliteConnection connection,
        SqliteTransaction transaction,
        JsonElement character)
    {
        if (!character.TryGetProperty("guild", out var guild)
            || guild.ValueKind != JsonValueKind.Object)
        {
            var stubName = character.GetStringOrEmpty("guildName");
            var stubRealm = character.GetStringOrEmpty("realm");
            if (string.IsNullOrWhiteSpace(stubName)
                || string.IsNullOrWhiteSpace(stubRealm))
            {
                return;
            }

            _ = EnsureGuildId(
                connection,
                transaction,
                stubRealm,
                stubName,
                character.GetNullableInt64("guildBankCapturedAt"),
                "{}");
            return;
        }

        var name = guild.GetStringOrEmpty("name");
        var realm = guild.GetStringOrEmpty("realm");
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(realm)) return;
        long guildId;
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText =
                """
                INSERT INTO bridge_guilds(
                    realm, name, motd, info, total_members, online_members,
                    captured_at, imported_utc, payload_json)
                VALUES (
                    $realm, $name, $motd, $info, $totalMembers, $onlineMembers,
                    $capturedAt, $importedUtc, $payloadJson)
                ON CONFLICT(realm, name) DO UPDATE SET
                    motd = excluded.motd,
                    info = excluded.info,
                    total_members = excluded.total_members,
                    online_members = excluded.online_members,
                    captured_at = excluded.captured_at,
                    imported_utc = excluded.imported_utc,
                    payload_json = excluded.payload_json
                RETURNING id;
                """;
            command.Parameters.AddWithValue("$realm", realm);
            command.Parameters.AddWithValue("$name", name);
            command.AddNullable("$motd", guild.GetNullableString("motd"));
            command.AddNullable("$info", guild.GetNullableString("info"));
            command.AddNullable("$totalMembers", guild.GetNullableInt64("totalMembers"));
            command.AddNullable("$onlineMembers", guild.GetNullableInt64("onlineMembers"));
            command.AddNullable("$capturedAt", guild.GetNullableInt64("capturedAt"));
            command.Parameters.AddWithValue("$importedUtc", DateTime.UtcNow.ToString("O"));
            command.Parameters.AddWithValue("$payloadJson", guild.GetRawText());
            guildId = (long)(command.ExecuteScalar()
                             ?? throw new InvalidOperationException(
                                 "Guild upsert returned no id."));
        }

        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM bridge_guild_ranks WHERE guild_id = $guildId;";
            delete.Parameters.AddWithValue("$guildId", guildId);
            delete.ExecuteNonQuery();
        }

        if (guild.TryGetProperty("ranks", out var ranks)
            && ranks.ValueKind == JsonValueKind.Array)
        {
            foreach (var rank in ranks.EnumerateArray())
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText =
                    """
                    INSERT INTO bridge_guild_ranks(
                        guild_id, rank_index, name, payload_json)
                    VALUES ($guildId, $rankIndex, $name, $payloadJson)
                    ON CONFLICT(guild_id, rank_index) DO UPDATE SET
                        name = excluded.name,
                        payload_json = excluded.payload_json;
                    """;
                command.Parameters.AddWithValue("$guildId", guildId);
                command.Parameters.AddWithValue(
                    "$rankIndex",
                    rank.GetNullableInt64("index") ?? 0);
                command.AddNullable("$name", rank.GetNullableString("name"));
                command.Parameters.AddWithValue("$payloadJson", rank.GetRawText());
                command.ExecuteNonQuery();
            }
        }

        if (guild.TryGetProperty("members", out var members)
            && members.ValueKind == JsonValueKind.Array)
        {
        foreach (var member in members.EnumerateArray())
        {
            long memberId;
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    """
                    INSERT INTO bridge_guild_members(
                        guild_id, name, guid, rank_name, rank_index, level,
                        class_name, class_token, zone, note, officer_note,
                        online, status, achievement_points, achievement_rank,
                        reputation_standing, years_offline, months_offline,
                        days_offline, hours_offline, payload_json)
                    VALUES (
                        $guildId, $name, $guid, $rankName, $rankIndex, $level,
                        $className, $classToken, $zone, $note, $officerNote,
                        $online, $status, $achievementPoints, $achievementRank,
                        $reputationStanding, $yearsOffline, $monthsOffline,
                        $daysOffline, $hoursOffline, $payloadJson)
                    ON CONFLICT(guild_id, name) DO UPDATE SET
                        guid = excluded.guid,
                        rank_name = excluded.rank_name,
                        rank_index = excluded.rank_index,
                        level = excluded.level,
                        class_name = excluded.class_name,
                        class_token = excluded.class_token,
                        zone = excluded.zone,
                        note = excluded.note,
                        officer_note = excluded.officer_note,
                        online = excluded.online,
                        status = excluded.status,
                        achievement_points = excluded.achievement_points,
                        achievement_rank = excluded.achievement_rank,
                        reputation_standing = excluded.reputation_standing,
                        years_offline = excluded.years_offline,
                        months_offline = excluded.months_offline,
                        days_offline = excluded.days_offline,
                        hours_offline = excluded.hours_offline,
                        payload_json = excluded.payload_json
                    RETURNING id;
                    """;
                command.Parameters.AddWithValue("$guildId", guildId);
                command.AddNullable("$name", member.GetNullableString("name"));
                command.AddNullable("$guid", member.GetNullableString("guid"));
                command.AddNullable("$rankName", member.GetNullableString("rank"));
                command.AddNullable("$rankIndex", member.GetNullableInt64("rankIndex"));
                command.AddNullable("$level", member.GetNullableInt64("level"));
                command.AddNullable("$className", member.GetNullableString("class"));
                command.AddNullable("$classToken", member.GetNullableString("classToken"));
                command.AddNullable("$zone", member.GetNullableString("zone"));
                command.AddNullable("$note", member.GetNullableString("note"));
                command.AddNullable("$officerNote", member.GetNullableString("officerNote"));
                command.Parameters.AddWithValue(
                    "$online",
                    member.GetBooleanOrDefault("online") ? 1 : 0);
                command.AddNullable("$status", member.GetNullableString("status"));
                command.AddNullable(
                    "$achievementPoints",
                    member.GetNullableInt64("achievementPoints"));
                command.AddNullable(
                    "$achievementRank",
                    member.GetNullableInt64("achievementRank"));
                command.AddNullable(
                    "$reputationStanding",
                    member.GetNullableInt64("reputationStanding"));
                command.AddNullable("$yearsOffline", member.GetNullableInt64("yearsOffline"));
                command.AddNullable("$monthsOffline", member.GetNullableInt64("monthsOffline"));
                command.AddNullable("$daysOffline", member.GetNullableInt64("daysOffline"));
                command.AddNullable("$hoursOffline", member.GetNullableInt64("hoursOffline"));
                command.Parameters.AddWithValue("$payloadJson", member.GetRawText());
                memberId = (long)(command.ExecuteScalar()
                                  ?? throw new InvalidOperationException(
                                      "Guild member insert returned no id."));
            }

            if (!member.TryGetProperty("professions", out var professions)
                || professions.ValueKind != JsonValueKind.Array) continue;
            using (var delete = connection.CreateCommand())
            {
                delete.Transaction = transaction;
                delete.CommandText =
                    "DELETE FROM bridge_guild_professions WHERE member_id = $memberId;";
                delete.Parameters.AddWithValue("$memberId", memberId);
                delete.ExecuteNonQuery();
            }
            foreach (var profession in professions.EnumerateArray())
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText =
                    """
                    INSERT INTO bridge_guild_professions(
                        member_id, skill_line, name, icon, skill_level,
                        max_skill_level, num_abilities, payload_json)
                    VALUES (
                        $memberId, $skillLine, $name, $icon, $skillLevel,
                        $maxSkillLevel, $numAbilities, $payloadJson);
                    """;
                command.Parameters.AddWithValue("$memberId", memberId);
                command.AddNullable("$skillLine", profession.GetNullableInt64("skillLine"));
                command.AddNullable("$name", profession.GetNullableString("name"));
                command.AddNullable("$icon", profession.GetNullableString("icon"));
                command.AddNullable("$skillLevel", profession.GetNullableInt64("skillLevel"));
                command.AddNullable(
                    "$maxSkillLevel",
                    profession.GetNullableInt64("maxSkillLevel"));
                command.AddNullable(
                    "$numAbilities",
                    profession.GetNullableInt64("numAbilities"));
                command.Parameters.AddWithValue("$payloadJson", profession.GetRawText());
                command.ExecuteNonQuery();
            }
        }
        }

        ImportGuildEvents(connection, transaction, guildId, guild);
    }

    private static void ReplaceItems(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long characterId,
        JsonElement character,
        string storage)
    {
        var preservedTextures = ReadPreservedItemTextures(
            connection, transaction, characterId, storage);
        DeleteRows(connection, transaction, "bridge_items", characterId, "storage", storage);
        if (!character.TryGetProperty(storage, out var items)
            || items.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var incomingItemIds = items.EnumerateArray()
            .Select(item => item.GetNullableInt64("itemId"))
            .Where(itemId => itemId is > 0)
            .Select(itemId => (int)itemId!.Value)
            .Distinct()
            .ToArray();
        var globalTextures = incomingItemIds.Length == 0
            ? new Dictionary<int, string>()
            : ResolveItemTexturesWithinTransaction(
                connection, transaction, incomingItemIds, preservedTextures);

        foreach (var item in items.EnumerateArray())
        {
            var payloadJson = item.GetRawText();
            var itemIdValue = item.GetNullableInt64("itemId");
            if (string.IsNullOrWhiteSpace(BridgeCharacterRepository.GetItemTexturePath(payloadJson))
                && itemIdValue is > 0)
            {
                var itemId = (int)itemIdValue.Value;
                if (preservedTextures.TryGetValue(itemId, out var preservedTexture))
                {
                    payloadJson = BridgeCharacterRepository.SetItemTexturePath(
                        payloadJson, preservedTexture);
                }
                else if (globalTextures.TryGetValue(itemId, out var globalTexture))
                {
                    payloadJson = BridgeCharacterRepository.SetItemTexturePath(
                        payloadJson, globalTexture);
                }
            }

            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                """
                INSERT INTO bridge_items(
                    character_id, storage, bag, slot, item_id, enchant_id,
                    gem1_id, gem2_id, gem3_id, gem4_id, reforge_id, upgrade_id,
                    quantity, item_level, quality, name, item_link, payload_json)
                VALUES (
                    $characterId, $storage, $bag, $slot, $itemId, $enchantId,
                    $gem1, $gem2, $gem3, $gem4, $reforgeId, $upgradeId,
                    $quantity, $itemLevel, $quality, $name, $itemLink, $payloadJson);
                """;
            command.Parameters.AddWithValue("$characterId", characterId);
            command.Parameters.AddWithValue("$storage", storage);
            command.AddNullable("$bag", item.GetNullableInt64("bag"));
            command.AddNullable("$slot", item.GetNullableInt64("slot"));
            command.AddNullable("$itemId", item.GetNullableInt64("itemId"));
            command.AddNullable("$enchantId", item.GetNullableInt64("enchantId"));
            var gems = item.TryGetProperty("gemIds", out var gemIds)
                       && gemIds.ValueKind == JsonValueKind.Array
                ? gemIds.EnumerateArray().Select(value => value.TryGetInt64(out var number)
                    ? (long?)number
                    : null).ToArray()
                : [];
            command.AddNullable("$gem1", gems.ElementAtOrDefault(0));
            command.AddNullable("$gem2", gems.ElementAtOrDefault(1));
            command.AddNullable("$gem3", gems.ElementAtOrDefault(2));
            command.AddNullable("$gem4", gems.ElementAtOrDefault(3));
            command.AddNullable("$reforgeId", item.GetNullableInt64("reforgeId"));
            command.AddNullable("$upgradeId", item.GetNullableInt64("upgradeId"));
            command.AddNullable("$quantity", item.GetNullableInt64("count"));
            command.AddNullable("$itemLevel", item.GetNullableInt64("itemLevel"));
            command.AddNullable("$quality", item.GetNullableInt64("quality"));
            command.AddNullable("$name", item.GetNullableString("name"));
            command.AddNullable("$itemLink", item.GetNullableString("link"));
            command.Parameters.AddWithValue("$payloadJson", payloadJson);
            command.ExecuteNonQuery();
        }
    }

    private static Dictionary<int, string> ReadPreservedItemTextures(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long characterId,
        string storage)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            SELECT item_id, payload_json
            FROM bridge_items
            WHERE character_id = $characterId
              AND storage = $storage
              AND item_id IS NOT NULL;
            """;
        command.Parameters.AddWithValue("$characterId", characterId);
        command.Parameters.AddWithValue("$storage", storage);
        using var reader = command.ExecuteReader();
        var result = new Dictionary<int, string>();
        while (reader.Read())
        {
            if (reader.IsDBNull(0)) continue;
            var itemId = reader.GetInt32(0);
            var texturePath = BridgeCharacterRepository.GetItemTexturePath(reader.GetString(1));
            if (string.IsNullOrWhiteSpace(texturePath)) continue;
            result.TryAdd(itemId, texturePath);
        }

        return result;
    }

    private static Dictionary<int, string> ResolveItemTexturesWithinTransaction(
        SqliteConnection connection,
        SqliteTransaction transaction,
        IReadOnlyCollection<int> itemIds,
        IReadOnlyDictionary<int, string> preservedTextures)
    {
        var missingIds = itemIds
            .Where(itemId => itemId > 0 && !preservedTextures.ContainsKey(itemId))
            .Distinct()
            .ToArray();
        if (missingIds.Length == 0) return new Dictionary<int, string>();

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            $"""
            SELECT item_id, payload_json
            FROM bridge_items
            WHERE item_id IN ({string.Join(',', missingIds)}) AND item_id IS NOT NULL
            UNION ALL
            SELECT item_id, payload_json
            FROM bridge_guild_bank_items
            WHERE item_id IN ({string.Join(',', missingIds)}) AND item_id IS NOT NULL;
            """;
        using var reader = command.ExecuteReader();
        var result = new Dictionary<int, string>();
        while (reader.Read())
        {
            if (reader.IsDBNull(0)) continue;
            var itemId = reader.GetInt32(0);
            if (result.ContainsKey(itemId)) continue;
            var texturePath = BridgeCharacterRepository.GetItemTexturePath(reader.GetString(1));
            if (string.IsNullOrWhiteSpace(texturePath)) continue;
            result[itemId] = texturePath;
        }

        return result;
    }

    private static void ReplaceTalents(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long characterId,
        JsonElement character)
    {
        DeleteRows(connection, transaction, "bridge_talents", characterId);
        if (!character.TryGetProperty("talents", out var talents)
            || talents.ValueKind != JsonValueKind.Array) return;

        foreach (var talent in talents.EnumerateArray())
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                """
                INSERT INTO bridge_talents(
                    character_id, talent_group, tier, column_index, spell_id,
                    name, selected, available, payload_json)
                VALUES (
                    $characterId, $group, $tier, $column, $spellId,
                    $name, $selected, $available, $payloadJson);
                """;
            command.Parameters.AddWithValue("$characterId", characterId);
            command.AddNullable("$group", talent.GetNullableInt64("group"));
            command.AddNullable("$tier", talent.GetNullableInt64("tier"));
            command.AddNullable("$column", talent.GetNullableInt64("column"));
            command.AddNullable("$spellId", talent.GetNullableInt64("spellId"));
            command.AddNullable("$name", talent.GetNullableString("name"));
            command.Parameters.AddWithValue("$selected", talent.GetBooleanOrDefault("selected") ? 1 : 0);
            command.Parameters.AddWithValue("$available", talent.GetBooleanOrDefault("available") ? 1 : 0);
            command.Parameters.AddWithValue("$payloadJson", talent.GetRawText());
            command.ExecuteNonQuery();
        }
    }

    private static void ReplaceGlyphs(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long characterId,
        JsonElement character)
    {
        DeleteRows(connection, transaction, "bridge_glyphs", characterId);
        if (!character.TryGetProperty("glyphs", out var glyphs)
            || glyphs.ValueKind != JsonValueKind.Array) return;

        foreach (var glyph in glyphs.EnumerateArray())
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                """
                INSERT INTO bridge_glyphs(
                    character_id, glyph_group, socket, glyph_type, spell_id,
                    name, enabled, payload_json)
                VALUES (
                    $characterId, $group, $socket, $glyphType, $spellId,
                    $name, $enabled, $payloadJson);
                """;
            command.Parameters.AddWithValue("$characterId", characterId);
            command.AddNullable("$group", glyph.GetNullableInt64("group"));
            command.AddNullable("$socket", glyph.GetNullableInt64("socket"));
            command.AddNullable("$glyphType", glyph.GetNullableInt64("glyphType"));
            command.AddNullable("$spellId", glyph.GetNullableInt64("spellId"));
            command.AddNullable("$name", glyph.GetNullableString("name"));
            command.Parameters.AddWithValue("$enabled", glyph.GetBooleanOrDefault("enabled") ? 1 : 0);
            command.Parameters.AddWithValue("$payloadJson", glyph.GetRawText());
            command.ExecuteNonQuery();
        }
    }

    private static void ReplaceSocial(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long characterId,
        JsonElement character,
        string propertyName,
        string kind)
    {
        DeleteRows(connection, transaction, "bridge_social", characterId, "kind", kind);
        if (!character.TryGetProperty(propertyName, out var entries)
            || entries.ValueKind != JsonValueKind.Array) return;

        foreach (var entry in entries.EnumerateArray())
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                """
                INSERT INTO bridge_social(
                    character_id, kind, name, level, class_name, area,
                    connected, status, note, payload_json)
                VALUES (
                    $characterId, $kind, $name, $level, $className, $area,
                    $connected, $status, $note, $payloadJson);
                """;
            command.Parameters.AddWithValue("$characterId", characterId);
            command.Parameters.AddWithValue("$kind", kind);
            command.AddNullable("$name", entry.GetNullableString("name"));
            command.AddNullable("$level", entry.GetNullableInt64("level"));
            command.AddNullable("$className", entry.GetNullableString("class"));
            command.AddNullable("$area", entry.GetNullableString("area"));
            command.Parameters.AddWithValue(
                "$connected",
                entry.GetBooleanOrDefault("connected") ? 1 : 0);
            command.AddNullable("$status", entry.GetNullableString("status"));
            command.AddNullable("$note", entry.GetNullableString("note"));
            command.Parameters.AddWithValue("$payloadJson", entry.GetRawText());
            command.ExecuteNonQuery();
        }
    }

    private static void ReplaceQuests(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long characterId,
        JsonElement character)
    {
        DeleteRows(connection, transaction, "bridge_quests", characterId);
        if (!character.TryGetProperty("quests", out var quests)
            || quests.ValueKind != JsonValueKind.Array) return;

        foreach (var quest in quests.EnumerateArray())
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                """
                INSERT INTO bridge_quests(
                    character_id, quest_id, title, level, suggested_group,
                    completion_state, frequency, quest_log_index, payload_json)
                VALUES (
                    $characterId, $questId, $title, $level, $suggestedGroup,
                    $completionState, $frequency, $questLogIndex, $payloadJson);
                """;
            command.Parameters.AddWithValue("$characterId", characterId);
            command.AddNullable("$questId", quest.GetNullableInt64("questId"));
            command.AddNullable("$title", quest.GetNullableString("title"));
            command.AddNullable("$level", quest.GetNullableInt64("level"));
            command.AddNullable("$suggestedGroup", quest.GetNullableInt64("suggestedGroup"));
            command.AddNullable("$completionState", quest.GetNullableInt64("complete"));
            command.AddNullable("$frequency", quest.GetNullableInt64("frequency"));
            command.AddNullable("$questLogIndex", quest.GetNullableInt64("index"));
            command.Parameters.AddWithValue("$payloadJson", quest.GetRawText());
            command.ExecuteNonQuery();
        }
    }

    private static void UpdateBankCapturedAt(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long characterId,
        JsonElement character)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "UPDATE bridge_characters SET bank_captured_at = $value WHERE id = $id;";
        command.AddNullable("$value", character.GetNullableInt64("bankCapturedAt"));
        command.Parameters.AddWithValue("$id", characterId);
        command.ExecuteNonQuery();
    }

    private static void DeleteRows(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string table,
        long characterId,
        string? discriminatorColumn = null,
        string? discriminatorValue = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = discriminatorColumn is null
            ? $"DELETE FROM {table} WHERE character_id = $characterId;"
            : $"DELETE FROM {table} WHERE character_id = $characterId "
              + $"AND {discriminatorColumn} = $discriminator;";
        command.Parameters.AddWithValue("$characterId", characterId);
        if (discriminatorColumn is not null)
        {
            command.Parameters.AddWithValue("$discriminator", discriminatorValue!);
        }
        command.ExecuteNonQuery();
    }

    private static void RecordImport(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string sourcePath,
        long accountId,
        long sourceSize,
        DateTime sourceModifiedUtc,
        string hash,
        int characterCount)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            INSERT INTO bridge_imports(
                source_path, account_id, source_size, source_modified_utc,
                payload_sha256, imported_utc, success, character_count, error)
            VALUES (
                $sourcePath, $accountId, $sourceSize, $sourceModifiedUtc,
                $hash, $importedUtc, 1, $characterCount, NULL);
            """;
        command.Parameters.AddWithValue("$sourcePath", sourcePath);
        command.Parameters.AddWithValue("$accountId", accountId);
        command.Parameters.AddWithValue("$sourceSize", sourceSize);
        command.Parameters.AddWithValue("$sourceModifiedUtc", sourceModifiedUtc.ToString("O"));
        command.Parameters.AddWithValue("$hash", hash);
        command.Parameters.AddWithValue("$importedUtc", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$characterCount", characterCount);
        command.ExecuteNonQuery();
    }

    private static void RecordFailure(
        SqliteConnection connection,
        string sourcePath,
        string error)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO bridge_imports(
                source_path, imported_utc, success, character_count, error)
            VALUES ($sourcePath, $importedUtc, 0, 0, $error);
            """;
        command.Parameters.AddWithValue("$sourcePath", sourcePath);
        command.Parameters.AddWithValue("$importedUtc", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$error", error);
        command.ExecuteNonQuery();
    }

    private static string GetAccountKey(string accountRoot, string filePath)
    {
        var relative = Path.GetRelativePath(accountRoot, filePath);
        var segments = relative.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 3
            || !segments[^2].Equals("SavedVariables", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Unexpected SavedVariables path: {filePath}");
        }
        return segments[0];
    }

    private static void CreateSchema(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            PRAGMA journal_mode = WAL;
            PRAGMA foreign_keys = ON;

            CREATE TABLE IF NOT EXISTS bridge_accounts (
                id INTEGER PRIMARY KEY,
                account_key TEXT NOT NULL UNIQUE,
                source_path TEXT NOT NULL,
                source_modified_utc TEXT NOT NULL,
                imported_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS bridge_characters (
                id INTEGER PRIMARY KEY,
                account_id INTEGER NOT NULL REFERENCES bridge_accounts(id) ON DELETE CASCADE,
                realm TEXT NOT NULL,
                name TEXT NOT NULL,
                guid TEXT,
                class_name TEXT,
                class_token TEXT,
                race_name TEXT,
                race_token TEXT,
                sex INTEGER,
                level INTEGER,
                faction TEXT,
                guild_name TEXT,
                guild_rank_name TEXT,
                guild_rank_index INTEGER,
                money INTEGER,
                total_time_played INTEGER,
                level_time_played INTEGER,
                specialization_id INTEGER,
                specialization_name TEXT,
                captured_at INTEGER,
                bank_captured_at INTEGER,
                imported_utc TEXT NOT NULL,
                payload_json TEXT NOT NULL,
                UNIQUE(account_id, realm, name)
            );

            CREATE TABLE IF NOT EXISTS bridge_items (
                id INTEGER PRIMARY KEY,
                character_id INTEGER NOT NULL REFERENCES bridge_characters(id) ON DELETE CASCADE,
                storage TEXT NOT NULL CHECK(storage IN ('equipment', 'inventory', 'bank')),
                bag INTEGER,
                slot INTEGER,
                item_id INTEGER,
                enchant_id INTEGER,
                gem1_id INTEGER,
                gem2_id INTEGER,
                gem3_id INTEGER,
                gem4_id INTEGER,
                reforge_id INTEGER,
                upgrade_id INTEGER,
                quantity INTEGER,
                item_level INTEGER,
                quality INTEGER,
                name TEXT,
                item_link TEXT,
                payload_json TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS bridge_talents (
                id INTEGER PRIMARY KEY,
                character_id INTEGER NOT NULL REFERENCES bridge_characters(id) ON DELETE CASCADE,
                talent_group INTEGER,
                tier INTEGER,
                column_index INTEGER,
                spell_id INTEGER,
                name TEXT,
                selected INTEGER NOT NULL,
                available INTEGER NOT NULL,
                payload_json TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS bridge_glyphs (
                id INTEGER PRIMARY KEY,
                character_id INTEGER NOT NULL REFERENCES bridge_characters(id) ON DELETE CASCADE,
                glyph_group INTEGER,
                socket INTEGER,
                glyph_type INTEGER,
                spell_id INTEGER,
                name TEXT,
                enabled INTEGER NOT NULL,
                payload_json TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS bridge_social (
                id INTEGER PRIMARY KEY,
                character_id INTEGER NOT NULL REFERENCES bridge_characters(id) ON DELETE CASCADE,
                kind TEXT NOT NULL CHECK(kind IN ('friend', 'ignore')),
                name TEXT,
                level INTEGER,
                class_name TEXT,
                area TEXT,
                connected INTEGER NOT NULL,
                status TEXT,
                note TEXT,
                payload_json TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS bridge_quests (
                id INTEGER PRIMARY KEY,
                character_id INTEGER NOT NULL REFERENCES bridge_characters(id) ON DELETE CASCADE,
                quest_id INTEGER,
                title TEXT,
                level INTEGER,
                suggested_group INTEGER,
                completion_state INTEGER,
                frequency INTEGER,
                quest_log_index INTEGER,
                payload_json TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS bridge_guilds (
                id INTEGER PRIMARY KEY,
                realm TEXT NOT NULL,
                name TEXT NOT NULL,
                motd TEXT,
                info TEXT,
                total_members INTEGER,
                online_members INTEGER,
                bank_money INTEGER,
                bank_captured_at INTEGER,
                captured_at INTEGER,
                imported_utc TEXT NOT NULL,
                payload_json TEXT NOT NULL,
                UNIQUE(realm, name)
            );

            CREATE TABLE IF NOT EXISTS bridge_guild_ranks (
                id INTEGER PRIMARY KEY,
                guild_id INTEGER NOT NULL REFERENCES bridge_guilds(id) ON DELETE CASCADE,
                rank_index INTEGER NOT NULL,
                name TEXT,
                payload_json TEXT NOT NULL,
                UNIQUE(guild_id, rank_index)
            );

            CREATE TABLE IF NOT EXISTS bridge_guild_members (
                id INTEGER PRIMARY KEY,
                guild_id INTEGER NOT NULL REFERENCES bridge_guilds(id) ON DELETE CASCADE,
                name TEXT,
                guid TEXT,
                rank_name TEXT,
                rank_index INTEGER,
                level INTEGER,
                class_name TEXT,
                class_token TEXT,
                zone TEXT,
                note TEXT,
                officer_note TEXT,
                online INTEGER NOT NULL,
                status TEXT,
                achievement_points INTEGER,
                achievement_rank INTEGER,
                reputation_standing INTEGER,
                years_offline INTEGER,
                months_offline INTEGER,
                days_offline INTEGER,
                hours_offline INTEGER,
                payload_json TEXT NOT NULL,
                UNIQUE(guild_id, name)
            );

            CREATE TABLE IF NOT EXISTS bridge_guild_professions (
                id INTEGER PRIMARY KEY,
                member_id INTEGER NOT NULL REFERENCES bridge_guild_members(id) ON DELETE CASCADE,
                skill_line INTEGER,
                name TEXT,
                icon TEXT,
                skill_level INTEGER,
                max_skill_level INTEGER,
                num_abilities INTEGER,
                payload_json TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS bridge_guild_bank_tabs (
                id INTEGER PRIMARY KEY,
                guild_id INTEGER NOT NULL REFERENCES bridge_guilds(id) ON DELETE CASCADE,
                tab_index INTEGER NOT NULL,
                name TEXT,
                icon TEXT,
                is_viewable INTEGER NOT NULL,
                can_deposit INTEGER NOT NULL,
                num_withdrawals INTEGER,
                remaining_withdrawals INTEGER,
                payload_json TEXT NOT NULL,
                UNIQUE(guild_id, tab_index)
            );

            CREATE TABLE IF NOT EXISTS bridge_guild_bank_items (
                id INTEGER PRIMARY KEY,
                tab_id INTEGER NOT NULL REFERENCES bridge_guild_bank_tabs(id) ON DELETE CASCADE,
                slot INTEGER,
                item_id INTEGER,
                quantity INTEGER,
                item_level INTEGER,
                quality INTEGER,
                name TEXT,
                item_link TEXT,
                payload_json TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS bridge_guild_events (
                id INTEGER PRIMARY KEY,
                guild_id INTEGER NOT NULL REFERENCES bridge_guilds(id) ON DELETE CASCADE,
                event_key TEXT NOT NULL,
                event_type TEXT,
                player1 TEXT,
                player2 TEXT,
                rank_name TEXT,
                years_ago INTEGER,
                months_ago INTEGER,
                days_ago INTEGER,
                hours_ago INTEGER,
                first_seen_at INTEGER,
                occurred_at INTEGER,
                payload_json TEXT NOT NULL,
                UNIQUE(guild_id, event_key)
            );

            CREATE TABLE IF NOT EXISTS bridge_guild_bank_events (
                id INTEGER PRIMARY KEY,
                guild_id INTEGER NOT NULL REFERENCES bridge_guilds(id) ON DELETE CASCADE,
                event_key TEXT NOT NULL,
                kind TEXT,
                transaction_type TEXT,
                player_name TEXT,
                tab_index INTEGER,
                item_link TEXT,
                quantity INTEGER,
                amount_copper INTEGER,
                years_ago INTEGER,
                months_ago INTEGER,
                days_ago INTEGER,
                hours_ago INTEGER,
                first_seen_at INTEGER,
                occurred_at INTEGER,
                payload_json TEXT NOT NULL,
                UNIQUE(guild_id, event_key)
            );

            CREATE TABLE IF NOT EXISTS bridge_imports (
                id INTEGER PRIMARY KEY,
                source_path TEXT NOT NULL,
                account_id INTEGER REFERENCES bridge_accounts(id) ON DELETE SET NULL,
                source_size INTEGER,
                source_modified_utc TEXT,
                payload_sha256 TEXT,
                imported_utc TEXT NOT NULL,
                success INTEGER NOT NULL,
                character_count INTEGER NOT NULL,
                error TEXT
            );

            CREATE TABLE IF NOT EXISTS bridge_calendar_events (
                id INTEGER PRIMARY KEY,
                account_id INTEGER NOT NULL REFERENCES bridge_accounts(id) ON DELETE CASCADE,
                event_key TEXT NOT NULL,
                title TEXT NOT NULL,
                description TEXT,
                calendar_type TEXT,
                event_type TEXT,
                texture TEXT,
                starts_at INTEGER NOT NULL,
                ends_at INTEGER NOT NULL,
                captured_at INTEGER,
                payload_json TEXT NOT NULL,
                UNIQUE(account_id, event_key)
            );

            CREATE TABLE IF NOT EXISTS bridge_pvp_events (
                id INTEGER PRIMARY KEY,
                character_id INTEGER NOT NULL REFERENCES bridge_characters(id) ON DELETE CASCADE,
                event_id TEXT NOT NULL,
                kind TEXT NOT NULL CHECK(kind IN ('kill', 'attacked', 'death')),
                occurred_at INTEGER NOT NULL,
                opponent_guid TEXT,
                opponent_name TEXT,
                opponent_class_name TEXT,
                opponent_class_token TEXT,
                opponent_race_name TEXT,
                opponent_sex INTEGER,
                zone_text TEXT,
                sub_zone_text TEXT,
                map_name TEXT,
                map_area_id INTEGER,
                position_x REAL,
                position_y REAL,
                instance_name TEXT,
                instance_type TEXT,
                payload_json TEXT NOT NULL,
                UNIQUE(character_id, event_id)
            );

            CREATE INDEX IF NOT EXISTS ix_bridge_characters_name
                ON bridge_characters(realm, name);
            CREATE INDEX IF NOT EXISTS ix_bridge_characters_guid
                ON bridge_characters(account_id, guid);
            CREATE INDEX IF NOT EXISTS ix_bridge_items_character_storage
                ON bridge_items(character_id, storage);
            CREATE INDEX IF NOT EXISTS ix_bridge_quests_character
                ON bridge_quests(character_id);
            CREATE INDEX IF NOT EXISTS ix_bridge_social_character_kind
                ON bridge_social(character_id, kind);
            CREATE INDEX IF NOT EXISTS ix_bridge_guild_members_guild
                ON bridge_guild_members(guild_id, rank_index, name);
            CREATE UNIQUE INDEX IF NOT EXISTS ux_bridge_guild_members_name
                ON bridge_guild_members(guild_id, name);
            CREATE INDEX IF NOT EXISTS ix_bridge_guild_professions_member
                ON bridge_guild_professions(member_id);
            CREATE INDEX IF NOT EXISTS ix_bridge_guild_bank_items_tab
                ON bridge_guild_bank_items(tab_id);
            CREATE INDEX IF NOT EXISTS ix_bridge_guild_events_guild
                ON bridge_guild_events(guild_id, occurred_at DESC);
            CREATE INDEX IF NOT EXISTS ix_bridge_guild_bank_events_guild
                ON bridge_guild_bank_events(guild_id, occurred_at DESC);
            CREATE INDEX IF NOT EXISTS ix_bridge_calendar_events_time
                ON bridge_calendar_events(starts_at, ends_at);
            CREATE INDEX IF NOT EXISTS ix_bridge_pvp_events_character_kind_time
                ON bridge_pvp_events(character_id, kind, occurred_at DESC);

            CREATE TABLE IF NOT EXISTS bridge_notes (
                account_id INTEGER NOT NULL REFERENCES bridge_accounts(id) ON DELETE CASCADE,
                scope TEXT NOT NULL CHECK(scope IN ('character', 'general')),
                character_realm TEXT NOT NULL DEFAULT '',
                character_name TEXT NOT NULL DEFAULT '',
                note_id TEXT NOT NULL,
                title TEXT NOT NULL DEFAULT '',
                body TEXT NOT NULL DEFAULT '',
                updated_at INTEGER NOT NULL DEFAULT 0,
                deleted INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (account_id, scope, character_realm, character_name, note_id)
            );

            CREATE INDEX IF NOT EXISTS ix_bridge_notes_account_scope
                ON bridge_notes(account_id, scope, character_realm, character_name);
            """;
        command.ExecuteNonQuery();
        BridgeDatabaseMigration.EnsureColumn(connection, "bridge_accounts", "notes_dirty", "INTEGER NOT NULL DEFAULT 0");
        BridgeDatabaseMigration.EnsureColumn(connection, "bridge_accounts", "notes_synced_utc", "TEXT");
        EnsureColumn(connection, "bridge_characters", "guid", "TEXT");
        EnsureColumn(connection, "bridge_characters", "total_time_played", "INTEGER");
        EnsureColumn(connection, "bridge_characters", "level_time_played", "INTEGER");
        EnsureColumn(connection, "bridge_guilds", "bank_money", "INTEGER");
        EnsureColumn(connection, "bridge_guilds", "bank_captured_at", "INTEGER");
        EnsureColumn(connection, "bridge_guild_events", "occurred_at", "INTEGER");
        EnsureColumn(connection, "bridge_guild_bank_events", "occurred_at", "INTEGER");
        BackfillEventOccurredAt(connection, "bridge_guild_events");
        BackfillEventOccurredAt(connection, "bridge_guild_bank_events");
    }

    private static void BackfillEventOccurredAt(SqliteConnection connection, string table)
    {
        using var select = connection.CreateCommand();
        select.CommandText =
            $"""
            SELECT id, first_seen_at, years_ago, months_ago, days_ago, hours_ago
            FROM {table}
            WHERE occurred_at IS NULL AND first_seen_at IS NOT NULL;
            """;
        var rows = new List<(long Id, long FirstSeenAt, long? Years, long? Months, long? Days, long? Hours)>();
        using (var reader = select.ExecuteReader())
        {
            while (reader.Read())
            {
                rows.Add((
                    reader.GetInt64(0),
                    reader.GetInt64(1),
                    reader.IsDBNull(2) ? null : reader.GetInt64(2),
                    reader.IsDBNull(3) ? null : reader.GetInt64(3),
                    reader.IsDBNull(4) ? null : reader.GetInt64(4),
                    reader.IsDBNull(5) ? null : reader.GetInt64(5)));
            }
        }

        if (rows.Count == 0) return;

        using var update = connection.CreateCommand();
        update.CommandText = $"UPDATE {table} SET occurred_at = $occurredAt WHERE id = $id;";
        var occurredParameter = update.Parameters.Add("$occurredAt", SqliteType.Integer);
        var idParameter = update.Parameters.Add("$id", SqliteType.Integer);
        foreach (var row in rows)
        {
            var occurredAt = BridgeGuildEventTime.EstimateOccurredAt(
                row.FirstSeenAt, row.Years, row.Months, row.Days, row.Hours);
            if (occurredAt is null) continue;
            occurredParameter.Value = occurredAt.Value;
            idParameter.Value = row.Id;
            update.ExecuteNonQuery();
        }
    }

    private static void EnsureColumn(
        SqliteConnection connection,
        string table,
        string column,
        string definition)
    {
        using var check = connection.CreateCommand();
        check.CommandText = $"PRAGMA table_info({table});";
        using var reader = check.ExecuteReader();
        while (reader.Read())
        {
            if (reader.GetString(1).Equals(column, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        reader.Close();
        using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition};";
        alter.ExecuteNonQuery();
    }
}

internal static class BridgeJsonExtensions
{
    public static string GetStringOrEmpty(this JsonElement element, string name) =>
        element.GetNullableString(name) ?? string.Empty;

    public static string? GetNullableString(this JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value)
            || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }
        return value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : value.ToString();
    }

    public static long? GetNullableInt64(this JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value)
            || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number))
        {
            return number;
        }
        return value.ValueKind == JsonValueKind.True ? 1
            : value.ValueKind == JsonValueKind.False ? 0
            : null;
    }

    public static double? GetNullableDouble(this JsonElement element, string name)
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

    public static int GetInt32OrDefault(this JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt32(out var number)
            ? number
            : 0;

    public static bool GetBooleanOrDefault(this JsonElement element, string name) =>
        element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.True;

    public static void AddNullable(
        this SqliteCommand command,
        string parameterName,
        object? value) =>
        command.Parameters.AddWithValue(parameterName, value ?? DBNull.Value);
}
