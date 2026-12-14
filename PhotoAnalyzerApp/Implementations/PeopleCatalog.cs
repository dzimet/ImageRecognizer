using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;
using PhotoAnalyzer.Models;

namespace PhotoAnalyzer.Implementations
{
    public sealed record CatalogPerson(string Name, IReadOnlyList<string> Aliases);

    public sealed record CatalogPersonDetail(
        string Name,
        IReadOnlyList<string> Aliases,
        int Templates,
        IReadOnlyList<string> SourceAlbums);

    // Central people catalog (ADR-0001): the only place person labels are
    // written. Holds canonical person identities and their portrait-of-record
    // template embeddings WITH provenance (source album + face ref). Album
    // detection/match state stays in each album's faces.db; joins go through
    // the canonical photo path. Losing this file loses label convenience,
    // not photo analysis — albums re-match against a restored catalog.
    public sealed class PeopleCatalog : IDisposable
    {
        public const int SchemaVersion = 2;

        private readonly SqliteConnection _connection;

        public PeopleCatalog(string databasePath)
        {
            _connection = AlbumDb.Open(databasePath);

            using var command = _connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS people (
                    id INTEGER PRIMARY KEY,
                    name TEXT NOT NULL UNIQUE COLLATE NOCASE,
                    aliases TEXT NOT NULL DEFAULT ''
                );
                CREATE TABLE IF NOT EXISTS templates (
                    id INTEGER PRIMARY KEY,
                    person_id INTEGER NOT NULL REFERENCES people(id),
                    embedding BLOB NOT NULL,
                    source_album TEXT NOT NULL,
                    source_ref TEXT NOT NULL,
                    model_version TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_templates_person ON templates(person_id);
                CREATE TABLE IF NOT EXISTS albums (
                    root TEXT PRIMARY KEY,
                    first_seen_utc TEXT NOT NULL,
                    last_seen_utc TEXT NOT NULL
                );
                """;
            command.ExecuteNonQuery();

            using var setVersion = _connection.CreateCommand();
            setVersion.CommandText = $"PRAGMA user_version = {SchemaVersion}";
            setVersion.ExecuteNonQuery();
        }

        // Recommended per-user location: ~/.local/share/photoanalyzer/people.db
        // (XDG_DATA_HOME honored; OS app-data folders elsewhere).
        public static string DefaultPath()
        {
            string? root;
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support");
            else
                root = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            if (string.IsNullOrWhiteSpace(root))
                root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
            return Path.Combine(root, "photoanalyzer", "people.db");
        }

        public IReadOnlyList<string> GetPeople()
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT name FROM people ORDER BY name COLLATE NOCASE";
            using var reader = command.ExecuteReader();
            var names = new List<string>();
            while (reader.Read()) names.Add(reader.GetString(0));
            return names;
        }

        public IReadOnlyList<CatalogPerson> GetPeopleWithAliases()
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT name, aliases FROM people ORDER BY name COLLATE NOCASE";
            using var reader = command.ExecuteReader();
            var people = new List<CatalogPerson>();
            while (reader.Read())
            {
                var aliases = reader.GetString(1)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                people.Add(new CatalogPerson(reader.GetString(0), aliases));
            }
            return people;
        }

        private static string[] SplitAliases(string aliases) =>
            aliases.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // Read-only catalog view for the `people` inspection verb: identity,
        // aliases, portrait-of-record count, and the distinct albums those
        // portraits came from (cross-album provenance). Never mutates the DB.
        public IReadOnlyList<CatalogPersonDetail> GetCatalog()
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT p.name, p.aliases, COUNT(t.id),
                       GROUP_CONCAT(DISTINCT CASE WHEN t.source_album <> '' THEN t.source_album ELSE NULL END)
                FROM people p LEFT JOIN templates t ON t.person_id = p.id
                GROUP BY p.id
                ORDER BY p.name COLLATE NOCASE
                """;
            using var reader = command.ExecuteReader();
            var people = new List<CatalogPersonDetail>();
            while (reader.Read())
            {
                var aliases = reader.GetString(1)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var albums = reader.IsDBNull(3)
                    ? Array.Empty<string>()
                    : reader.GetString(3)
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                people.Add(new CatalogPersonDetail(
                    reader.GetString(0), aliases, checked((int)reader.GetInt64(2)), albums));
            }
            return people;
        }

        // Album registry (P3-6b): the album roots this catalog has seen, so
        // cross-album features (search, propagation) can enumerate targets
        // without separate config. Written on every catalog-backed operation;
        // idempotent (re-seeing an album only bumps last_seen).
        public void NoteAlbum(string albumRoot)
        {
            var root = PhotoKeys.Normalize(albumRoot);
            if (root.Length > 1)
                root = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var now = DateTime.UtcNow.ToString("O");
            using var command = _connection.CreateCommand();
            command.CommandText = """
                INSERT INTO albums (root, first_seen_utc, last_seen_utc)
                VALUES ($r, $now, $now)
                ON CONFLICT(root) DO UPDATE SET last_seen_utc = excluded.last_seen_utc
                """;
            command.Parameters.AddWithValue("$r", root);
            command.Parameters.AddWithValue("$now", now);
            command.ExecuteNonQuery();
        }

        public IReadOnlyList<string> GetAlbums()
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT root FROM albums ORDER BY root";
            using var reader = command.ExecuteReader();
            var albums = new List<string>();
            while (reader.Read()) albums.Add(reader.GetString(0));
            return albums;
        }

        public bool SetAliases(string person, string aliases)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "UPDATE people SET aliases = $aliases WHERE name = $name COLLATE NOCASE";
            command.Parameters.AddWithValue("$aliases", aliases ?? "");
            command.Parameters.AddWithValue("$name", person);
            return command.ExecuteNonQuery() > 0;
        }

        // Re-enrolling the same source_ref replaces its template (idempotent
        // label/analyze cycles); templates are the portraits-of-record.
        public void Enroll(string person, string sourceAlbum, string sourceRef, float[] embedding)
        {
            using var transaction = _connection.BeginTransaction();
            var personId = GetOrCreatePersonId(person);

            using (var delete = _connection.CreateCommand())
            {
                delete.CommandText = "DELETE FROM templates WHERE person_id = $id AND source_ref = $ref";
                delete.Parameters.AddWithValue("$id", personId);
                delete.Parameters.AddWithValue("$ref", sourceRef);
                delete.ExecuteNonQuery();
            }

            using var insert = _connection.CreateCommand();
            insert.CommandText = """
                INSERT INTO templates (person_id, embedding, source_album, source_ref, model_version)
                VALUES ($id, $emb, $album, $ref, $ver)
                """;
            insert.Parameters.AddWithValue("$id", personId);
            insert.Parameters.AddWithValue("$emb", ToBytes(embedding));
            insert.Parameters.AddWithValue("$album", PhotoKeys.Normalize(sourceAlbum));
            insert.Parameters.AddWithValue("$ref", sourceRef);
            insert.Parameters.AddWithValue("$ver", SqliteFaceRepository.ModelVersion);
            insert.ExecuteNonQuery();
            transaction.Commit();
        }

        public PersonMatch? Match(float[] embedding, double threshold)
        {
            var best = RankedCandidates(embedding, 1);
            return best.Count > 0 && best[0].Similarity >= threshold ? best[0] : null;
        }

        public IReadOnlyList<PersonMatch> RankedCandidates(float[] embedding, int topN)
        {
            var bestPerPerson = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT p.name, t.embedding FROM templates t JOIN people p ON p.id = t.person_id";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var name = reader.GetString(0);
                var similarity = (float)FaceMath.CosineSimilarity(embedding, FromBytes(ReadBlob(reader, 1)));
                if (!bestPerPerson.TryGetValue(name, out var best) || similarity > best)
                    bestPerPerson[name] = similarity;
            }
            return bestPerPerson
                .OrderByDescending(kv => kv.Value)
                .Take(topN)
                .Select(kv => new PersonMatch(kv.Key, kv.Value))
                .ToList();
        }

        public IEnumerable<(string Name, float[] Embedding)> GetTemplates()
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT p.name, t.embedding FROM templates t JOIN people p ON p.id = t.person_id";
            using var reader = command.ExecuteReader();
            while (reader.Read())
                yield return (reader.GetString(0), FromBytes(ReadBlob(reader, 1)));
        }

        public bool DeletePerson(string person)
        {
            long? personId;
            using (var select = _connection.CreateCommand())
            {
                select.CommandText = "SELECT id FROM people WHERE name = $name COLLATE NOCASE";
                select.Parameters.AddWithValue("$name", person);
                var value = select.ExecuteScalar();
                if (value == null) return false;
                personId = (long)value;
            }

            using var transaction = _connection.BeginTransaction();
            using (var deleteTemplates = _connection.CreateCommand())
            {
                deleteTemplates.CommandText = "DELETE FROM templates WHERE person_id = $id";
                deleteTemplates.Parameters.AddWithValue("$id", personId);
                deleteTemplates.ExecuteNonQuery();
            }
            using (var deletePerson = _connection.CreateCommand())
            {
                deletePerson.CommandText = "DELETE FROM people WHERE id = $id";
                deletePerson.Parameters.AddWithValue("$id", personId);
                deletePerson.ExecuteNonQuery();
            }
            transaction.Commit();
            return true;
        }

        // Album-move repair: rewrites provenance prefixes from oldRoot to newRoot
        // (canonical absolute paths). Returns affected template rows.
        public int Repath(string oldRoot, string newRoot)
        {
            var old = PhotoKeys.Normalize(oldRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var replacement = PhotoKeys.Normalize(newRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            var rows = new List<(long Id, string Album, string Ref)>();
            using (var select = _connection.CreateCommand())
            {
                select.CommandText = "SELECT id, source_album, source_ref FROM templates";
                using var reader = select.ExecuteReader();
                while (reader.Read())
                    rows.Add((reader.GetInt64(0), reader.GetString(1), reader.GetString(2)));
            }

            var updated = 0;
            using var transaction = _connection.BeginTransaction();
            using (var update = _connection.CreateCommand())
            {
                update.CommandText = "UPDATE templates SET source_album = $album, source_ref = $ref WHERE id = $id";
                update.Parameters.AddWithValue("$album", "");
                update.Parameters.AddWithValue("$ref", "");
                update.Parameters.AddWithValue("$id", 0L);
                foreach (var (id, album, sourceRef) in rows)
                {
                    var newAlbum = SwapPrefix(album, old, replacement);
                    var newRef = SwapPrefix(sourceRef, old, replacement);
                    if (newAlbum == album && newRef == sourceRef) continue;
                    update.Parameters["$album"].Value = newAlbum;
                    update.Parameters["$ref"].Value = newRef;
                    update.Parameters["$id"].Value = id;
                    update.ExecuteNonQuery();
                    updated++;
                }
            }
            transaction.Commit();
            return updated;
        }

        // Unify a duplicate identity into a canonical one (catalog-only — the
        // album-local linkage cache refreshes on the next analyze/rematch, when
        // faces resolve against the surviving canonical template set).
        // Returns the number of templates moved; -1 when source is missing or
        // equals target. The source's name and aliases are absorbed by target.
        public int Merge(string source, string target)
        {
            if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(target)) return -1;
            if (source.Equals(target, StringComparison.OrdinalIgnoreCase)) return -1;

            long? sourceId;
            using (var sel = _connection.CreateCommand())
            {
                sel.CommandText = "SELECT id FROM people WHERE name = $n COLLATE NOCASE";
                sel.Parameters.AddWithValue("$n", source);
                sourceId = sel.ExecuteScalar() as long?;
            }
            if (sourceId == null) return -1;

            using var transaction = _connection.BeginTransaction();
            var targetId = GetOrCreatePersonId(target);

            string AliasString(long id)
            {
                using var c = _connection.CreateCommand();
                c.CommandText = "SELECT aliases FROM people WHERE id = $id";
                c.Parameters.AddWithValue("$id", id);
                return (string?)c.ExecuteScalar() ?? "";
            }

            var merged = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { target };
            foreach (var alias in SplitAliases(AliasString(targetId))
                         .Concat(new[] { source })
                         .Concat(SplitAliases(AliasString(sourceId!.Value))))
                if (seen.Add(alias)) merged.Add(alias);

            using (var update = _connection.CreateCommand())
            {
                update.CommandText = "UPDATE people SET aliases = $a WHERE id = $id";
                update.Parameters.AddWithValue("$a", string.Join(", ", merged));
                update.Parameters.AddWithValue("$id", targetId);
                update.ExecuteNonQuery();
            }

            int moved;
            using (var move = _connection.CreateCommand())
            {
                move.CommandText = "UPDATE templates SET person_id = $t WHERE person_id = $s";
                move.Parameters.AddWithValue("$t", targetId);
                move.Parameters.AddWithValue("$s", sourceId);
                moved = move.ExecuteNonQuery();
            }

            using (var delete = _connection.CreateCommand())
            {
                delete.CommandText = "DELETE FROM people WHERE id = $id";
                delete.Parameters.AddWithValue("$id", sourceId);
                delete.ExecuteNonQuery();
            }

            transaction.Commit();
            return moved;
        }

        public int TemplateCount()
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM templates";
            return checked((int)(long)command.ExecuteScalar()!);
        }

        private static string SwapPrefix(string value, string oldRoot, string newRoot)
        {
            var full = oldRoot + Path.DirectorySeparatorChar;
            if (value.Equals(oldRoot, StringComparison.Ordinal)) return newRoot;
            return value.StartsWith(full, StringComparison.Ordinal)
                ? newRoot + value.Substring(oldRoot.Length)
                : value;
        }

        private long GetOrCreatePersonId(string person)
        {
            using var select = _connection.CreateCommand();
            select.CommandText = "SELECT id FROM people WHERE name = $name COLLATE NOCASE";
            select.Parameters.AddWithValue("$name", person);
            var existing = select.ExecuteScalar();
            if (existing != null) return (long)existing;

            using var insert = _connection.CreateCommand();
            insert.CommandText = "INSERT INTO people (name) VALUES ($name) RETURNING id";
            insert.Parameters.AddWithValue("$name", person);
            return (long)insert.ExecuteScalar()!;
        }

        private static byte[] ReadBlob(SqliteDataReader reader, int ordinal) => (byte[])reader.GetValue(ordinal);

        private static byte[] ToBytes(float[] values) => MemoryMarshal.AsBytes(values.AsSpan()).ToArray();

        private static float[] FromBytes(byte[] bytes)
        {
            if (bytes.Length % 4 != 0) throw new InvalidDataException("Embedding blob has invalid length.");
            return MemoryMarshal.Cast<byte, float>(bytes.AsSpan()).ToArray();
        }

        public void Dispose() => _connection.Dispose();
    }
}
