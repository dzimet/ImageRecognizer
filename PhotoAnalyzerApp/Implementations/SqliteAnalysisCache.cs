using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;
using PhotoAnalyzer.Interfaces;

namespace PhotoAnalyzer.Implementations
{
    public sealed class SqliteAnalysisCache : IAnalysisCache, IDisposable
    {
        private readonly SqliteConnection _connection;

        public SqliteAnalysisCache(string databasePath)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(databasePath));
            if (directory != null) Directory.CreateDirectory(directory);

            _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString());
            _connection.Open();

            using var command = _connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS analysis_cache (
                    photo_path TEXT PRIMARY KEY,
                    last_write_ticks INTEGER NOT NULL,
                    length INTEGER NOT NULL,
                    min_score REAL NOT NULL,
                    description TEXT NOT NULL
                );
                """;
            command.ExecuteNonQuery();
        }

        public string? GetCachedDescription(string photoPath, DateTime lastWriteUtc, long length, double minScore)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT description FROM analysis_cache
                WHERE photo_path = $path AND last_write_ticks = $ticks AND length = $length AND min_score = $min
                """;
            command.Parameters.AddWithValue("$path", photoPath);
            command.Parameters.AddWithValue("$ticks", lastWriteUtc.Ticks);
            command.Parameters.AddWithValue("$length", length);
            command.Parameters.AddWithValue("$min", minScore);
            return command.ExecuteScalar() as string;
        }

        public void Store(string photoPath, DateTime lastWriteUtc, long length, double minScore, string description)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                INSERT INTO analysis_cache (photo_path, last_write_ticks, length, min_score, description)
                VALUES ($path, $ticks, $length, $min, $desc)
                ON CONFLICT(photo_path) DO UPDATE SET
                    last_write_ticks = $ticks, length = $length, min_score = $min, description = $desc
                """;
            command.Parameters.AddWithValue("$path", photoPath);
            command.Parameters.AddWithValue("$ticks", lastWriteUtc.Ticks);
            command.Parameters.AddWithValue("$length", length);
            command.Parameters.AddWithValue("$min", minScore);
            command.Parameters.AddWithValue("$desc", description);
            command.ExecuteNonQuery();
        }

        public int Prune(IReadOnlyCollection<string> existingPaths)
        {
            var existing = new HashSet<string>(existingPaths);
            var stale = new List<string>();
            using (var select = _connection.CreateCommand())
            {
                select.CommandText = "SELECT photo_path FROM analysis_cache";
                using var reader = select.ExecuteReader();
                while (reader.Read())
                {
                    var path = reader.GetString(0);
                    if (!existing.Contains(path)) stale.Add(path);
                }
            }

            if (stale.Count == 0) return 0;
            using var transaction = _connection.BeginTransaction();
            using (var delete = _connection.CreateCommand())
            {
                delete.CommandText = "DELETE FROM analysis_cache WHERE photo_path = $path";
                delete.Parameters.AddWithValue("$path", 0);
                foreach (var path in stale)
                {
                    delete.Parameters["$path"].Value = path;
                    delete.ExecuteNonQuery();
                }
            }
            transaction.Commit();
            return stale.Count;
        }

        public int Remove(IReadOnlyCollection<string> photoPaths)
        {
            if (photoPaths.Count == 0) return 0;
            using var transaction = _connection.BeginTransaction();
            using (var delete = _connection.CreateCommand())
            {
                delete.CommandText = "DELETE FROM analysis_cache WHERE photo_path = $path";
                delete.Parameters.AddWithValue("$path", 0);
                foreach (var path in photoPaths)
                {
                    delete.Parameters["$path"].Value = path;
                    delete.ExecuteNonQuery();
                }
            }
            transaction.Commit();
            return photoPaths.Count;
        }

        public void Dispose() => _connection.Dispose();
    }
}
