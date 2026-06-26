using Microsoft.Data.Sqlite;

namespace PandaWOW.Launcher.Bridge;

public sealed class BridgeNotesRepository(string databasePath)
{
    public bool EnsureSchema(SqliteConnection connection)
    {
        using (var accounts = connection.CreateCommand())
        {
            accounts.CommandText =
                "SELECT name FROM sqlite_master WHERE type = 'table' AND name = 'bridge_accounts';";
            var accountsTable = accounts.ExecuteScalar() as string;
            if (string.IsNullOrEmpty(accountsTable))
            {
                return false;
            }
        }

        using var command = connection.CreateCommand();
        command.CommandText =
            """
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
        return true;
    }

    public IReadOnlyList<BridgeNoteListItem> GetNotes(
        long accountId,
        BridgeNotesScope scope,
        string? realm = null,
        string? name = null,
        bool includeDeleted = false)
    {
        if (!File.Exists(databasePath)) return [];
        using var connection = OpenReadOnly();
        if (!TableExists(connection, "bridge_notes")) return [];

        var trimmedRealm = (realm ?? string.Empty).Trim();
        var trimmedName = (name ?? string.Empty).Trim();
        var normalizedName = BridgeNotesTextNormalizer.Normalize(trimmedName);
        var deletedFilter = includeDeleted ? string.Empty : "\n              AND deleted = 0";

        using var command = connection.CreateCommand();
        if (scope == BridgeNotesScope.Character)
        {
            command.CommandText =
                $"""
                SELECT character_name, note_id, title, body, updated_at, deleted
                FROM bridge_notes
                WHERE account_id = $accountId
                  AND scope = $scope
                  AND TRIM(character_realm) = $realm{deletedFilter}
                ORDER BY updated_at DESC, title COLLATE NOCASE;
                """;
            command.Parameters.AddWithValue("$accountId", accountId);
            command.Parameters.AddWithValue("$scope", ToScope(scope));
            command.Parameters.AddWithValue("$realm", trimmedRealm);
        }
        else
        {
            command.CommandText =
                $"""
                SELECT note_id, title, body, updated_at, deleted
                FROM bridge_notes
                WHERE account_id = $accountId
                  AND scope = $scope
                  AND character_realm = ''
                  AND character_name = ''{deletedFilter}
                ORDER BY updated_at DESC, title COLLATE NOCASE;
                """;
            command.Parameters.AddWithValue("$accountId", accountId);
            command.Parameters.AddWithValue("$scope", ToScope(scope));
        }

        using var reader = command.ExecuteReader();
        var result = new List<BridgeNoteListItem>();
        while (reader.Read())
        {
            if (scope == BridgeNotesScope.Character)
            {
                var characterName = reader.GetString(0);
                if (!CharacterNamesMatch(characterName, trimmedName, normalizedName))
                {
                    continue;
                }

                result.Add(ReadNoteListItem(reader, 1));
                continue;
            }

            result.Add(ReadNoteListItem(reader, 0));
        }

        return result;
    }

    public void UpsertNote(
        long accountId,
        BridgeNotesScope scope,
        BridgeNoteRecord note,
        string? realm = null,
        string? name = null)
    {
        using var connection = OpenWrite();
        if (!EnsureSchema(connection)) return;
        using var transaction = connection.BeginTransaction();
        UpsertNoteRow(connection, transaction, accountId, scope, note, realm, name);
        MarkDirty(connection, transaction, accountId);
        transaction.Commit();
    }

    public void DeleteNote(
        long accountId,
        BridgeNotesScope scope,
        string noteId,
        string? realm = null,
        string? name = null)
    {
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        UpsertNote(
            accountId,
            scope,
            new BridgeNoteRecord
            {
                Id = noteId,
                Title = string.Empty,
                Body = string.Empty,
                UpdatedAt = timestamp,
                Deleted = true
            },
            realm,
            name);
    }

    public bool IsDirty(long accountId)
    {
        if (!File.Exists(databasePath)) return false;
        using var connection = OpenReadOnly();
        if (!TableExists(connection, "bridge_accounts")) return false;
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT notes_dirty FROM bridge_accounts WHERE id = $accountId;";
        command.Parameters.AddWithValue("$accountId", accountId);
        var value = command.ExecuteScalar();
        return ReadBooleanFlag(value);
    }

    public DateTimeOffset? GetLastSyncedUtc(long accountId)
    {
        if (!File.Exists(databasePath)) return null;
        using var connection = OpenReadOnly();
        if (!TableExists(connection, "bridge_accounts")) return null;
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT notes_synced_utc FROM bridge_accounts WHERE id = $accountId;";
        command.Parameters.AddWithValue("$accountId", accountId);
        var value = command.ExecuteScalar() as string;
        return value is string text
               && DateTimeOffset.TryParse(text, out var syncedAt)
            ? syncedAt
            : null;
    }

    public void ImportPayload(long accountId, BridgeNotesPayload payload)
    {
        using var connection = OpenWrite();
        if (!EnsureSchema(connection)) return;
        BridgeNotesPayloadNormalizer.Normalize(payload);
        using var transaction = connection.BeginTransaction();
        var existing = BuildPayload(connection, transaction, accountId);
        var merged = BridgeNotesMerger.Merge(existing, payload);
        ReplaceAccountNotes(connection, transaction, accountId, merged);
        transaction.Commit();
    }

    public BridgeNotesPayload ExportPayload(long accountId)
    {
        using var connection = OpenWrite();
        if (!EnsureSchema(connection)) return BridgeNotesMerger.CreateEmpty();
        using var transaction = connection.BeginTransaction();
        var payload = BuildPayload(connection, transaction, accountId);
        transaction.Commit();
        return payload;
    }

    public void MarkSynced(long accountId)
    {
        using var connection = OpenWrite();
        if (!EnsureSchema(connection)) return;
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            UPDATE bridge_accounts
            SET notes_dirty = 0,
                notes_synced_utc = $syncedUtc
            WHERE id = $accountId;
            """;
        command.Parameters.AddWithValue("$accountId", accountId);
        command.Parameters.AddWithValue("$syncedUtc", DateTime.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    public long? ResolveAccountId(string accountKey)
    {
        if (!File.Exists(databasePath)) return null;
        using var connection = OpenReadOnly();
        if (!TableExists(connection, "bridge_accounts")) return null;
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT id FROM bridge_accounts WHERE account_key = $accountKey;";
        command.Parameters.AddWithValue("$accountKey", accountKey);
        var value = command.ExecuteScalar();
        return value is long id ? id : value is int intId ? intId : null;
    }

    private static void UpsertNoteRow(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId,
        BridgeNotesScope scope,
        BridgeNoteRecord note,
        string? realm,
        string? name)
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
                $noteId, $title, $body, $updatedAt, $deleted)
            ON CONFLICT(account_id, scope, character_realm, character_name, note_id)
            DO UPDATE SET
                title = excluded.title,
                body = excluded.body,
                updated_at = excluded.updated_at,
                deleted = excluded.deleted;
            """;
        command.Parameters.AddWithValue("$accountId", accountId);
        command.Parameters.AddWithValue("$scope", ToScope(scope));
        command.Parameters.AddWithValue("$realm", BridgeNotesTextNormalizer.Normalize((realm ?? string.Empty).Trim()));
        command.Parameters.AddWithValue("$name", BridgeNotesTextNormalizer.Normalize((name ?? string.Empty).Trim()));
        command.Parameters.AddWithValue("$noteId", note.Id);
        command.Parameters.AddWithValue("$title", BridgeNotesTextNormalizer.Normalize(note.Title));
        command.Parameters.AddWithValue("$body", BridgeNotesTextNormalizer.Normalize(note.Body));
        command.Parameters.AddWithValue("$updatedAt", note.UpdatedAt);
        command.Parameters.AddWithValue("$deleted", note.Deleted ? 1 : 0);
        command.ExecuteNonQuery();
    }

    private static void MarkDirty(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "UPDATE bridge_accounts SET notes_dirty = 1 WHERE id = $accountId;";
        command.Parameters.AddWithValue("$accountId", accountId);
        command.ExecuteNonQuery();
    }

    private static BridgeNotesPayload BuildPayload(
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

            var key = BridgeNotesCharacterKey.Format(realm.Trim(), name.Trim());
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

    private static void ReplaceAccountNotes(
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
                    BridgeNotesScope.Character,
                    note,
                    realm,
                    name);
            }
        }

        foreach (var note in payload.GeneralNotes.Notes)
        {
            UpsertNoteRow(connection, transaction, accountId, BridgeNotesScope.General, note, string.Empty, string.Empty);
        }
    }

    private static string ToScope(BridgeNotesScope scope) =>
        scope == BridgeNotesScope.General ? "general" : "character";

    private SqliteConnection OpenWrite() => Open(SqliteOpenMode.ReadWriteCreate);

    private SqliteConnection OpenReadOnly()
    {
        if (!File.Exists(databasePath))
        {
            return Open(SqliteOpenMode.ReadWriteCreate);
        }

        try
        {
            return Open(SqliteOpenMode.ReadOnly);
        }
        catch (SqliteException)
        {
            return Open(SqliteOpenMode.ReadWriteCreate);
        }
    }

    private SqliteConnection Open(SqliteOpenMode mode)
    {
        if (mode != SqliteOpenMode.ReadOnly)
        {
            Directory.CreateDirectory(
                Path.GetDirectoryName(databasePath) ?? AppContext.BaseDirectory);
        }

        var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = mode,
                Cache = SqliteCacheMode.Shared,
                ForeignKeys = true
            }.ToString());
        connection.Open();
        return connection;
    }

    private static bool TableExists(SqliteConnection connection, string tableName)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $tableName LIMIT 1;";
        command.Parameters.AddWithValue("$tableName", tableName);
        return command.ExecuteScalar() is not null;
    }

    private static bool ReadBooleanFlag(object? value) =>
        value switch
        {
            long number => number != 0,
            int number => number != 0,
            _ => false
        };

    private static bool CharacterNamesMatch(
        string storedName,
        string requestedName,
        string normalizedRequestedName)
    {
        if (storedName.Equals(requestedName, StringComparison.Ordinal)) return true;
        if (storedName.Equals(requestedName, StringComparison.OrdinalIgnoreCase)) return true;
        return BridgeNotesTextNormalizer.Normalize(storedName)
            .Equals(normalizedRequestedName, StringComparison.OrdinalIgnoreCase);
    }

    private static BridgeNoteListItem ReadNoteListItem(SqliteDataReader reader, int startIndex) =>
        new(
            reader.GetString(startIndex),
            BridgeNotesTextNormalizer.Normalize(reader.GetString(startIndex + 1)),
            BridgeNotesTextNormalizer.Normalize(reader.GetString(startIndex + 2)),
            reader.GetInt64(startIndex + 3),
            reader.GetInt64(startIndex + 4) != 0);
}

internal static class BridgeDatabaseMigration
{
    public static void EnsureColumn(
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
