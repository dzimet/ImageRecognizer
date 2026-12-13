using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;

namespace PhotoAnalyzer.Implementations
{
    // Schema versioning (PRAGMA user_version) plus data migrations for faces.db.
    // Each store's constructor calls Ensure(); it is idempotent and safe to run
    // from multiple connections to the same database.
    //
    // Going forward: bump CurrentSchemaVersion and add a case to Migrate() when a
    // DDL change lands. Keep the CREATE TABLE IF NOT EXISTS statements in the
    // stores as a safety net so a fresh database still comes up correctly.
    public static class SqliteMigrations
    {
        public const int CurrentSchemaVersion = 2;

        private static readonly string[] PhotoPathTables = { "stage_results", "faces", "image_embeddings" };

        public static void Ensure(SqliteConnection connection, string databasePath)
        {
            var current = ReadUserVersion(connection);

            // The key normalization must always hold, including on databases written
            // before this migration frame existed, so it is not version-gated.
            NormalizePhotoKeys(connection, databasePath);

            // v2: composite photo+model primary keys so two model versions can coexist
            // (side-by-side eval A/B). Table-content detection keeps this idempotent and
            // makes it a no-op on fresh databases, whatever version stamp they carry.
            if (current != CurrentSchemaVersion)
            {
                RebuildForCompositeKeys(connection, "image_embeddings",
                    "photo_path TEXT PRIMARY KEY",
                    """
                    CREATE TABLE image_embeddings_new (
                        photo_path TEXT NOT NULL,
                        model_version TEXT NOT NULL,
                        last_write_ticks INTEGER NOT NULL,
                        length INTEGER NOT NULL,
                        embedding BLOB NOT NULL,
                        PRIMARY KEY (photo_path, model_version)
                    );
                    """);
                RebuildForCompositeKeys(connection, "stage_results",
                    "PRIMARY KEY (photo_path, stage)",
                    """
                    CREATE TABLE stage_results_new (
                        photo_path TEXT NOT NULL,
                        stage TEXT NOT NULL,
                        model_version TEXT NOT NULL,
                        params_hash TEXT NOT NULL,
                        last_write_ticks INTEGER NOT NULL,
                        length INTEGER NOT NULL,
                        result TEXT NOT NULL,
                        PRIMARY KEY (photo_path, stage, model_version)
                    );
                    """);

                using var set = connection.CreateCommand();
                set.CommandText = $"PRAGMA user_version = {CurrentSchemaVersion}";
                set.ExecuteNonQuery();
            }
        }

        // Rebuilds a table when its stored DDL still matches the pre-v2 shape.
        // The old PK constrained fewer columns than the new one, so the copy cannot
        // collide; a fresh database already has the new DDL and is left untouched.
        private static void RebuildForCompositeKeys(SqliteConnection connection, string table, string oldPkMarker, string createNewDdl)
        {
            string? ddl;
            using (var select = connection.CreateCommand())
            {
                select.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = $name";
                select.Parameters.AddWithValue("$name", table);
                ddl = select.ExecuteScalar() as string;
            }

            if (ddl == null || !ddl.Contains(oldPkMarker, StringComparison.OrdinalIgnoreCase)) return;

            using var transaction = connection.BeginTransaction();
            using (var rebuild = connection.CreateCommand())
            {
                var columns = string.Join(", ", OldColumns(connection, table));
                rebuild.CommandText = $"""
                    ALTER TABLE {table} RENAME TO {table}_v1old;
                    {createNewDdl}
                    ALTER TABLE {table}_new RENAME TO {table};
                    INSERT INTO {table} ({columns}) SELECT {columns} FROM {table}_v1old;
                    DROP TABLE {table}_v1old;
                    """;
                rebuild.ExecuteNonQuery();
            }
            transaction.Commit();
        }

        private static IEnumerable<string> OldColumns(SqliteConnection connection, string table)
        {
            var columns = new List<string>();
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT name FROM pragma_table_info('{table}')";
            using var reader = command.ExecuteReader();
            while (reader.Read()) columns.Add(reader.GetString(0));
            return columns;
        }

        private static long ReadUserVersion(SqliteConnection connection)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version";
            return Convert.ToInt64(command.ExecuteScalar());
        }

        // Rewrites pre-canonicalization relative photo_path values (and absolute
        // variants with different casing/normalization) to PhotoKeys.Normalize form.
        // Resolution candidates, in order: relative to the current working directory
        // (the cwd the rows were most likely written from), then relative to the
        // album directory that owns the database. Rows that resolve to no existing
        // file are left alone; the next analyze prunes them and recomputes.
        private static void NormalizePhotoKeys(SqliteConnection connection, string databasePath)
        {
            var albumDir = Path.GetDirectoryName(Path.GetFullPath(databasePath)) ?? ".";

            foreach (var table in PhotoPathTables)
            {
                if (!TableExists(connection, table)) continue;

                var stale = new List<string>();
                using (var select = connection.CreateCommand())
                {
                    select.CommandText = $"SELECT photo_path FROM {table}";
                    using var reader = select.ExecuteReader();
                    while (reader.Read())
                    {
                        var path = reader.GetString(0);
                        if (!Path.IsPathRooted(path)) stale.Add(path);
                    }
                }

                if (stale.Count == 0) continue;

                using var transaction = connection.BeginTransaction();
                using (var update = connection.CreateCommand())
                {
                    update.CommandText = $"UPDATE OR IGNORE {table} SET photo_path = $new WHERE photo_path = $old";
                    update.Parameters.AddWithValue("$old", "");
                    update.Parameters.AddWithValue("$new", "");
                    foreach (var old in stale)
                    {
                        var resolved = Resolve(old, albumDir);
                        if (resolved == null) continue;
                        update.Parameters["$old"].Value = old;
                        update.Parameters["$new"].Value = resolved;
                        update.ExecuteNonQuery();
                    }
                }
                transaction.Commit();
            }
        }

        private static string? Resolve(string relative, string albumDir)
        {
            var fromCwd = PhotoKeys.Normalize(relative);
            if (File.Exists(fromCwd)) return fromCwd;

            var fromAlbum = PhotoKeys.Normalize(Path.Combine(albumDir, Path.GetFileName(relative)));
            if (File.Exists(fromAlbum)) return fromAlbum;

            return null;
        }

        private static bool TableExists(SqliteConnection connection, string table)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name";
            command.Parameters.AddWithValue("$name", table);
            return (long)command.ExecuteScalar()! > 0;
        }
    }
}
