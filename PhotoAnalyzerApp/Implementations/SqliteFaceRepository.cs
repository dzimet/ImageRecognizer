using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;
using PhotoAnalyzer.Interfaces;
using PhotoAnalyzer.Models;

namespace PhotoAnalyzer.Implementations
{
    public sealed class SqliteFaceRepository : IFaceRepository, IDisposable
    {
        public const string ModelVersion = "buffalo_l";

        private readonly SqliteConnection _connection;

        public SqliteFaceRepository(string databasePath)
        {
            _connection = AlbumDb.Open(databasePath);

            using var command = _connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS people (
                    id INTEGER PRIMARY KEY,
                    name TEXT NOT NULL UNIQUE
                );
                CREATE TABLE IF NOT EXISTS templates (
                    id INTEGER PRIMARY KEY,
                    person_id INTEGER NOT NULL REFERENCES people(id),
                    embedding BLOB NOT NULL,
                    source_path TEXT,
                    model_version TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS faces (
                    id INTEGER PRIMARY KEY,
                    photo_path TEXT NOT NULL,
                    x REAL NOT NULL, y REAL NOT NULL, w REAL NOT NULL, h REAL NOT NULL,
                    score REAL NOT NULL,
                    embedding BLOB NOT NULL,
                    landmarks BLOB,
                    person_id INTEGER NULL REFERENCES people(id),
                    similarity REAL NULL,
                    model_version TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_faces_photo ON faces(photo_path);
                CREATE INDEX IF NOT EXISTS idx_faces_person ON faces(person_id);
                """;
            command.ExecuteNonQuery();

            EnsureClusterColumn();
            SqliteMigrations.Ensure(_connection, databasePath);
        }

        // Adds faces.cluster_id to pre-clustering databases.
        private void EnsureClusterColumn()
        {
            using (var check = _connection.CreateCommand())
            {
                check.CommandText = "SELECT COUNT(*) FROM pragma_table_info('faces') WHERE name = 'cluster_id'";
                if ((long)check.ExecuteScalar()! > 0) return;
            }

            using var migrate = _connection.CreateCommand();
            migrate.CommandText = """
                ALTER TABLE faces ADD COLUMN cluster_id INTEGER;
                CREATE INDEX IF NOT EXISTS idx_faces_cluster ON faces(cluster_id);
                """;
            migrate.ExecuteNonQuery();
        }

        public IReadOnlyList<string> GetPeople()
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT name FROM people ORDER BY name";
            using var reader = command.ExecuteReader();
            var names = new List<string>();
            while (reader.Read()) names.Add(reader.GetString(0));
            return names;
        }

        public void Enroll(string person, string sourcePath, float[] embedding)
        {
            using var transaction = _connection.BeginTransaction();

            var personId = GetOrCreatePersonId(person);

            using (var delete = _connection.CreateCommand())
            {
                delete.CommandText = "DELETE FROM templates WHERE source_path = $path";
                delete.Parameters.AddWithValue("$path", sourcePath);
                delete.ExecuteNonQuery();
            }

            using var insert = _connection.CreateCommand();
            insert.CommandText = "INSERT INTO templates (person_id, embedding, source_path, model_version) VALUES ($id, $emb, $path, $ver)";
            insert.Parameters.AddWithValue("$id", personId);
            insert.Parameters.AddWithValue("$emb", ToBytes(embedding));
            insert.Parameters.AddWithValue("$path", sourcePath);
            insert.Parameters.AddWithValue("$ver", ModelVersion);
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
            var bestPerPerson = new Dictionary<string, float>();
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT p.name, t.embedding FROM templates t JOIN people p ON p.id = t.person_id";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var name = reader.GetString(0);
                var stored = FromBytes(ReadBlob(reader, 1));
                var similarity = (float)FaceMath.CosineSimilarity(embedding, stored);
                if (!bestPerPerson.TryGetValue(name, out var best) || similarity > best)
                    bestPerPerson[name] = similarity;
            }
            return bestPerPerson
                .OrderByDescending(kv => kv.Value)
                .Take(topN)
                .Select(kv => new PersonMatch(kv.Key, kv.Value))
                .ToList();
        }

        public void ReplacePhotoFaces(string photoPath, IReadOnlyList<MatchedFace> faces)
        {
            using var transaction = _connection.BeginTransaction();
            using (var delete = _connection.CreateCommand())
            {
                delete.CommandText = "DELETE FROM faces WHERE photo_path = $path";
                delete.Parameters.AddWithValue("$path", photoPath);
                delete.ExecuteNonQuery();
            }

            foreach (var face in faces)
            {
                long? personId = face.Match == null ? null : GetPersonId(face.Match.Name);
                using var insert = _connection.CreateCommand();
                insert.CommandText = """
                    INSERT INTO faces (photo_path, x, y, w, h, score, embedding, landmarks, person_id, similarity, model_version)
                    VALUES ($path, $x, $y, $w, $h, $score, $emb, $lm, $person, $sim, $ver)
                    """;
                insert.Parameters.AddWithValue("$path", photoPath);
                insert.Parameters.AddWithValue("$x", face.Face.X);
                insert.Parameters.AddWithValue("$y", face.Face.Y);
                insert.Parameters.AddWithValue("$w", face.Face.Width);
                insert.Parameters.AddWithValue("$h", face.Face.Height);
                insert.Parameters.AddWithValue("$score", face.Face.Score);
                insert.Parameters.AddWithValue("$emb", ToBytes(face.Embedding));
                insert.Parameters.AddWithValue("$lm", ToBytes(face.Face.Landmarks));
                insert.Parameters.AddWithValue("$person", (object?)personId ?? DBNull.Value);
                insert.Parameters.AddWithValue("$sim", (object?)(float?)face.Match?.Similarity ?? DBNull.Value);
                insert.Parameters.AddWithValue("$ver", ModelVersion);
                insert.ExecuteNonQuery();
            }
            transaction.Commit();
        }

        // (name, source_path, embedding) for every enrolled template — used by
        // people-import to migrate album-local identities into the catalog.
        public IReadOnlyList<(string Name, string SourcePath, float[] Embedding)> GetTemplateEmbeddings()
        {
            var result = new List<(string, string, float[])>();
            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT p.name, t.source_path, t.embedding FROM templates t
                JOIN people p ON p.id = t.person_id ORDER BY p.name, t.source_path
                """;
            using var reader = command.ExecuteReader();
            while (reader.Read())
                result.Add((reader.GetString(0), reader.IsDBNull(1) ? "" : reader.GetString(1), FromBytes(ReadBlob(reader, 2))));
            return result;
        }

        public IReadOnlyList<StoredFace> GetUnmatchedFaces(int limit)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT id, photo_path, x, y, w, h, score, embedding, landmarks FROM faces WHERE person_id IS NULL ORDER BY id LIMIT $limit";
            command.Parameters.AddWithValue("$limit", limit);
            using var reader = command.ExecuteReader();
            return ReadFaces(reader);
        }

        public IReadOnlyList<(string PhotoPath, float Similarity)> FindPersonPhotos(string person)
        {
            var results = new List<(string, float)>();
            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT f.photo_path, MAX(f.similarity) FROM faces f
                JOIN people p ON p.id = f.person_id
                WHERE p.name = $name
                GROUP BY f.photo_path ORDER BY 2 DESC
                """;
            command.Parameters.AddWithValue("$name", person);
            using var reader = command.ExecuteReader();
            while (reader.Read())
                results.Add((reader.GetString(0), (float)reader.GetDouble(1)));
            return results;
        }

        public bool DeletePerson(string person)
        {
            var personId = GetPersonId(person);
            if (personId == null) return false;

            using var transaction = _connection.BeginTransaction();
            using (var delete = _connection.CreateCommand())
            {
                delete.CommandText = "DELETE FROM templates WHERE person_id = $id";
                delete.Parameters.AddWithValue("$id", personId);
                delete.ExecuteNonQuery();
            }
            using (var unmatch = _connection.CreateCommand())
            {
                unmatch.CommandText = "UPDATE faces SET person_id = NULL, similarity = NULL WHERE person_id = $id";
                unmatch.Parameters.AddWithValue("$id", personId);
                unmatch.ExecuteNonQuery();
            }
            using (var delete = _connection.CreateCommand())
            {
                delete.CommandText = "DELETE FROM people WHERE id = $id";
                delete.Parameters.AddWithValue("$id", personId);
                delete.ExecuteNonQuery();
            }
            transaction.Commit();
            return true;
        }

        // Drops face rows for photos no longer in the album. Enrollment templates are
        // deliberately kept (deleting the source snapshot must not erase an identity);
        // people are removed only via DeletePerson.
        public int PrunePhotos(IReadOnlyCollection<string> existingPhotoPaths)
        {
            var existing = new HashSet<string>(existingPhotoPaths);
            var stale = new List<string>();

            using (var select = _connection.CreateCommand())
            {
                select.CommandText = "SELECT photo_path FROM faces";
                using var reader = select.ExecuteReader();
                while (reader.Read())
                {
                    var path = reader.GetString(0);
                    if (!existing.Contains(path)) stale.Add(path);
                }
            }

            if (stale.Count == 0) return 0;

            using var transaction = _connection.BeginTransaction();
            using (var deleteFaces = _connection.CreateCommand())
            {
                deleteFaces.CommandText = "DELETE FROM faces WHERE photo_path = $path";
                deleteFaces.Parameters.AddWithValue("$path", 0);
                foreach (var path in stale)
                {
                    deleteFaces.Parameters["$path"].Value = path;
                    deleteFaces.ExecuteNonQuery();
                }
            }
            transaction.Commit();
            return stale.Count;
        }

        // Rebuilds cluster ids over all unmatched faces (matched faces keep no
        // cluster). Call after analyses and before review/label.
        public int Recluster(double threshold)
        {
            var faces = new List<(long Id, float[] Embedding)>();
            using (var select = _connection.CreateCommand())
            {
                select.CommandText = "SELECT id, embedding FROM faces WHERE person_id IS NULL ORDER BY id";
                using var reader = select.ExecuteReader();
                while (reader.Read())
                    faces.Add((reader.GetInt64(0), FromBytes(ReadBlob(reader, 1))));
            }

            var assignment = FaceClusterer.Cluster(faces, threshold);

            using var transaction = _connection.BeginTransaction();
            using (var reset = _connection.CreateCommand())
            {
                reset.CommandText = "UPDATE faces SET cluster_id = NULL";
                reset.ExecuteNonQuery();
            }
            using (var update = _connection.CreateCommand())
            {
                update.CommandText = "UPDATE faces SET cluster_id = $cluster WHERE id = $id";
                update.Parameters.AddWithValue("$cluster", 0L);
                update.Parameters.AddWithValue("$id", 0L);
                foreach (var (faceId, clusterId) in assignment)
                {
                    update.Parameters["$cluster"].Value = clusterId;
                    update.Parameters["$id"].Value = faceId;
                    update.ExecuteNonQuery();
                }
            }
            transaction.Commit();
            return assignment.Count;
        }

        // Groups unmatched faces by cluster id, largest cluster first.
        public IReadOnlyList<FaceCluster> GetClusters()
        {
            var grouped = new Dictionary<long, List<StoredFace>>();
            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT id, photo_path, x, y, w, h, score, embedding, landmarks, cluster_id
                FROM faces WHERE cluster_id IS NOT NULL ORDER BY cluster_id, id
                """;
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var landmarks = reader.IsDBNull(8) ? new float[0] : FromBytes(ReadBlob(reader, 8));
                var face = new FaceDetection(
                    (float)reader.GetDouble(2), (float)reader.GetDouble(3),
                    (float)reader.GetDouble(4), (float)reader.GetDouble(5),
                    (float)reader.GetDouble(6), landmarks);
                var stored = new StoredFace(reader.GetInt64(0), reader.GetString(1), face, null, FromBytes(ReadBlob(reader, 7)));
                var clusterId = reader.GetInt64(9);
                if (!grouped.TryGetValue(clusterId, out var list)) grouped[clusterId] = list = new List<StoredFace>();
                list.Add(stored);
            }

            var clusters = grouped
                .Select(kv => new FaceCluster(kv.Key, kv.Value))
                .ToList();
            clusters.Sort((a, b) => b.Faces.Count != a.Faces.Count
                ? b.Faces.Count.CompareTo(a.Faces.Count)
                : a.Id.CompareTo(b.Id));
            return clusters;
        }

        public IReadOnlyList<ClusterSuggestion> SuggestForCluster(
            IReadOnlyList<(string PhotoPath, float[] Embedding)> clusterFaces, int topN)
        {
            var templates = new List<(string, float[])>();
            using (var command = _connection.CreateCommand())
            {
                command.CommandText = "SELECT p.name, t.embedding FROM templates t JOIN people p ON p.id = t.person_id";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                    templates.Add((reader.GetString(0), FromBytes(ReadBlob(reader, 1))));
            }
            return ClusterSuggestionScoring.Rank(
                clusterFaces, templates, GetPhotoTimes, GetPersonPhotoTimes, topN);
        }

        // taken_at for a set of album photo paths (null when unknown). photo_metadata
        // lives in the same faces.db but is owned by SqlitePhotoMetadata; a not-yet-
        // created table just yields nulls, which degrades suggestions to similarity.
        internal IReadOnlyList<DateTime?> GetPhotoTimes(IReadOnlyList<string> paths)
        {
            var results = new DateTime?[paths.Count];
            for (int i = 0; i < paths.Count; i++) results[i] = null;
            if (paths.Count == 0 || !HasPhotoMetadata()) return results;

            var index = new Dictionary<string, int>(StringComparer.Ordinal);
            using var command = _connection.CreateCommand();
            var placeholders = new List<string>();
            for (int i = 0; i < paths.Count; i++)
            {
                if (!index.ContainsKey(paths[i])) index[paths[i]] = i;
                var name = $"$p{i}";
                placeholders.Add(name);
                command.Parameters.AddWithValue(name, paths[i]);
            }
            command.CommandText =
                $"SELECT photo_path, taken_at_ticks FROM photo_metadata WHERE photo_path IN ({string.Join(",", placeholders)})";
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    if (reader.IsDBNull(1) || !index.TryGetValue(reader.GetString(0), out var slot)) continue;
                    results[slot] = new DateTime(reader.GetInt64(1), DateTimeKind.Utc);
                }
            }
            return results;
        }

        // taken_at for every album photo currently matched to a person — the anchor
        // set temporal locality is measured against.
        internal IReadOnlyList<DateTime> GetPersonPhotoTimes(string person)
        {
            var result = new List<DateTime>();
            if (!HasPhotoMetadata()) return result;
            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT pm.taken_at_ticks FROM faces f
                JOIN photo_metadata pm ON pm.photo_path = f.photo_path
                JOIN people p ON p.id = f.person_id
                WHERE p.name = $name AND pm.taken_at_ticks IS NOT NULL
                """;
            command.Parameters.AddWithValue("$name", person);
            using var reader = command.ExecuteReader();
            while (reader.Read())
                result.Add(new DateTime(reader.GetInt64(0), DateTimeKind.Utc));
            return result;
        }

        private bool HasPhotoMetadata()
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'photo_metadata'";
            return command.ExecuteScalar() != null;
        }

        // Ensures a people row exists for the given name (linkage cache used by
        // the catalog decorator, where templates live centrally but face rows
        // still reference an album-local person id).
        public long EnsurePersonLinkage(string name) => GetOrCreatePersonId(name);

        // Matches still-unmatched faces against current templates (e.g. after
        // label added new ones) and returns the affected photo paths.
        public IReadOnlyList<string> RematchUnmatched(double threshold)
        {
            var templates = new List<(long PersonId, float[] Embedding)>();
            using (var select = _connection.CreateCommand())
            {
                select.CommandText = "SELECT person_id, embedding FROM templates";
                using var reader = select.ExecuteReader();
                while (reader.Read())
                    templates.Add((reader.GetInt64(0), FromBytes(ReadBlob(reader, 1))));
            }
            return RematchUnmatchedAgainstTemplates(templates, threshold);
        }

        // Catalog variant: templates come from the central people catalog as
        // (name, embedding) pairs; names are resolved to album-local person ids
        // on demand. Same matching semantics as RematchUnmatched. With
        // apply=false this is a side-effect-free preview (no person rows, no
        // updates) that returns the photo paths that WOULD be relabeled.
        public IReadOnlyList<string> RematchUnmatchedAgainst(IReadOnlyList<(string Name, float[] Embedding)> catalogTemplates, double threshold, bool apply = true)
        {
            if (catalogTemplates.Count == 0) return new List<string>();

            var affected = new HashSet<string>();
            var nameToId = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            using var transaction = _connection.BeginTransaction();
            using (var select = _connection.CreateCommand())
            using (var update = _connection.CreateCommand())
            {
                select.CommandText = "SELECT id, photo_path, embedding FROM faces WHERE person_id IS NULL ORDER BY id";
                update.CommandText = "UPDATE faces SET person_id = $person, similarity = $sim, cluster_id = NULL WHERE id = $id";
                update.Parameters.AddWithValue("$person", 0L);
                update.Parameters.AddWithValue("$sim", 0.0);
                update.Parameters.AddWithValue("$id", 0L);

                using var reader = select.ExecuteReader();
                var pending = new List<(long Id, string PhotoPath, float[] Embedding)>();
                while (reader.Read())
                    pending.Add((reader.GetInt64(0), reader.GetString(1), FromBytes(ReadBlob(reader, 2))));

                foreach (var (id, photoPath, embedding) in pending)
                {
                    string? bestName = null;
                    var bestSimilarity = double.MinValue;
                    foreach (var (name, template) in catalogTemplates)
                    {
                        var similarity = FaceMath.CosineSimilarity(embedding, template);
                        if (similarity > bestSimilarity)
                        {
                            bestSimilarity = similarity;
                            bestName = name;
                        }
                    }
                    if (bestSimilarity < threshold || bestName == null) continue;

                    if (apply)
                    {
                        if (!nameToId.TryGetValue(bestName, out var personId))
                        {
                            personId = GetOrCreatePersonId(bestName);
                            nameToId[bestName] = personId;
                        }
                        update.Parameters["$person"].Value = personId;
                        update.Parameters["$sim"].Value = (float)bestSimilarity;
                        update.Parameters["$id"].Value = id;
                        update.ExecuteNonQuery();
                    }

                    affected.Add(photoPath);
                }
            }
            if (apply) transaction.Commit();
            else transaction.Rollback();
            return new List<string>(affected);
        }

        private IReadOnlyList<string> RematchUnmatchedAgainstTemplates(List<(long PersonId, float[] Embedding)> templates, double threshold)
        {
            if (templates.Count == 0) return new List<string>();

            var affected = new HashSet<string>();
            using var transaction = _connection.BeginTransaction();
            using (var select = _connection.CreateCommand())
            using (var update = _connection.CreateCommand())
            {
                select.CommandText = "SELECT id, photo_path, embedding FROM faces WHERE person_id IS NULL ORDER BY id";
                update.CommandText = "UPDATE faces SET person_id = $person, similarity = $sim, cluster_id = NULL WHERE id = $id";
                update.Parameters.AddWithValue("$person", 0L);
                update.Parameters.AddWithValue("$sim", 0.0);
                update.Parameters.AddWithValue("$id", 0L);

                using var reader = select.ExecuteReader();
                var pending = new List<(long Id, string PhotoPath, float[] Embedding)>();
                while (reader.Read())
                    pending.Add((reader.GetInt64(0), reader.GetString(1), FromBytes(ReadBlob(reader, 2))));

                foreach (var (id, photoPath, embedding) in pending)
                {
                    var bestPerson = 0L;
                    var bestSimilarity = double.MinValue;
                    foreach (var (personId, template) in templates)
                    {
                        var similarity = FaceMath.CosineSimilarity(embedding, template);
                        if (similarity > bestSimilarity)
                        {
                            bestSimilarity = similarity;
                            bestPerson = personId;
                        }
                    }
                    if (bestSimilarity < threshold) continue;

                    update.Parameters["$person"].Value = bestPerson;
                    update.Parameters["$sim"].Value = (float)bestSimilarity;
                    update.Parameters["$id"].Value = id;
                    update.ExecuteNonQuery();
                    affected.Add(photoPath);
                }
            }
            transaction.Commit();
            return new List<string>(affected);
        }

        // Cross-album person search (read-only): scan every stored face
        // embedding (matched or not) against a set of template embeddings and
        // return the best similarity per photo that clears the threshold. Used
        // by people-search with one person's catalog templates.
        public IReadOnlyList<(string PhotoPath, double Similarity)> SearchFacesAgainst(
            IReadOnlyList<float[]> templates, double threshold)
        {
            if (templates.Count == 0) return new List<(string, double)>();
            var best = new Dictionary<string, double>(StringComparer.Ordinal);
            using var select = _connection.CreateCommand();
            select.CommandText = "SELECT photo_path, embedding FROM faces ORDER BY id";
            using var reader = select.ExecuteReader();
            while (reader.Read())
            {
                var photoPath = reader.GetString(0);
                var embedding = FromBytes(ReadBlob(reader, 1));
                var max = double.MinValue;
                foreach (var template in templates)
                {
                    var similarity = FaceMath.CosineSimilarity(embedding, template);
                    if (similarity > max) max = similarity;
                }
                if (max < threshold) continue;
                if (!best.TryGetValue(photoPath, out var existing) || max > existing)
                    best[photoPath] = max;
            }
            return best.OrderByDescending(kv => kv.Value)
                .Select(kv => (kv.Key, kv.Value))
                .ToList();
        }

        // Album-move repair: rewrites photo_path (faces) and templates.source_path
        // prefixes from oldRoot to newRoot so cached detections survive a rename.
        // Point --album at the album's NEW location (its faces.db), with the OLD
        // path as --from. Returns affected rows.
        public int Repath(string oldRoot, string newRoot)
        {
            var old = PhotoKeys.Normalize(oldRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var replacement = PhotoKeys.Normalize(newRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var oldPrefix = old + Path.DirectorySeparatorChar;

            var targets = new[] { ("faces", "photo_path"), ("templates", "source_path"),
                                  ("stage_results", "photo_path"), ("image_embeddings", "photo_path") };
            var updated = 0;
            using var transaction = _connection.BeginTransaction();
            foreach (var (table, column) in targets)
            {
                if (!TableExists(table)) continue;
                var stale = new List<(long RowId, string Value)>();
                using (var select = _connection.CreateCommand())
                {
                    select.CommandText = $"SELECT rowid, {column} FROM {table}";
                    using var reader = select.ExecuteReader();
                    while (reader.Read())
                    {
                        var value = reader.IsDBNull(1) ? null : reader.GetString(1);
                        if (value != null && value.StartsWith(oldPrefix, StringComparison.Ordinal))
                            stale.Add((reader.GetInt64(0), value));
                    }
                }
                if (stale.Count == 0) continue;

                using var update = _connection.CreateCommand();
                update.CommandText = $"UPDATE {table} SET {column} = $v WHERE rowid = $rid";
                update.Parameters.AddWithValue("$v", "");
                update.Parameters.AddWithValue("$rid", 0L);
                foreach (var (rowId, value) in stale)
                {
                    update.Parameters["$v"].Value = replacement + value.Substring(old.Length);
                    update.Parameters["$rid"].Value = rowId;
                    update.ExecuteNonQuery();
                    updated++;
                }
            }
            transaction.Commit();
            return updated;
        }

        private bool TableExists(string table)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name";
            command.Parameters.AddWithValue("$name", table);
            return (long)command.ExecuteScalar()! > 0;
        }

        private long GetOrCreatePersonId(string person)
        {
            using var select = _connection.CreateCommand();
            select.CommandText = "SELECT id FROM people WHERE name = $name";
            select.Parameters.AddWithValue("$name", person);
            var existing = select.ExecuteScalar();
            if (existing != null) return (long)existing;

            using var insert = _connection.CreateCommand();
            insert.CommandText = "INSERT INTO people (name) VALUES ($name) RETURNING id";
            insert.Parameters.AddWithValue("$name", person);
            return (long)insert.ExecuteScalar()!;
        }

        private long? GetPersonId(string person)
        {
            using var select = _connection.CreateCommand();
            select.CommandText = "SELECT id FROM people WHERE name = $name";
            select.Parameters.AddWithValue("$name", person);
            var value = select.ExecuteScalar();
            return value == null ? null : (long)value;
        }

        private static IReadOnlyList<StoredFace> ReadFaces(SqliteDataReader reader)
        {
            var faces = new List<StoredFace>();
            while (reader.Read())
            {
                var landmarks = reader.IsDBNull(8) ? new float[0] : FromBytes(ReadBlob(reader, 8));
                var face = new FaceDetection(
                    (float)reader.GetDouble(2), (float)reader.GetDouble(3),
                    (float)reader.GetDouble(4), (float)reader.GetDouble(5),
                    (float)reader.GetDouble(6), landmarks);
                faces.Add(new StoredFace(reader.GetInt64(0), reader.GetString(1), face, null, FromBytes(ReadBlob(reader, 7))));
            }
            return faces;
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
