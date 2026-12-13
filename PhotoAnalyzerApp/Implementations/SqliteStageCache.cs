using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;
using PhotoAnalyzer.Interfaces;

namespace PhotoAnalyzer.Implementations
{
    public sealed class SqliteStageCache : IStageCache, IDisposable
    {
        public const string SceneStage = "scene";
        public const string FacesStage = "faces";

        private readonly SqliteConnection _connection;

        public SqliteStageCache(string databasePath)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(databasePath));
            if (directory != null) Directory.CreateDirectory(directory);

            _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString());
            _connection.Open();

            using (var command = _connection.CreateCommand())
            {
                command.CommandText = """
                    CREATE TABLE IF NOT EXISTS stage_results (
                        photo_path TEXT NOT NULL,
                        stage TEXT NOT NULL,
                        model_version TEXT NOT NULL,
                        params_hash TEXT NOT NULL,
                        last_write_ticks INTEGER NOT NULL,
                        length INTEGER NOT NULL,
                        result TEXT NOT NULL,
                        PRIMARY KEY (photo_path, stage, model_version)
                    );
                    """;
                command.ExecuteNonQuery();
            }

            MigrateLegacyAnalysisCache();
            SqliteMigrations.Ensure(_connection, databasePath);
        }

        // Folds the N2 single-stage analysis_cache rows into stage_results as scene
        // stage entries (min_score becomes the params hash), then drops the old table.
        private void MigrateLegacyAnalysisCache()
        {
            using var check = _connection.CreateCommand();
            check.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'analysis_cache'";
            if ((long)check.ExecuteScalar()! == 0) return;

            using var command = _connection.CreateCommand();
            command.CommandText = $"""
                INSERT OR IGNORE INTO stage_results
                    (photo_path, stage, model_version, params_hash, last_write_ticks, length, result)
                SELECT photo_path, 'scene', '{LocalOnnxImageAnalyzer.ModelVersion}', min_score, last_write_ticks, length,
                    CASE WHEN instr(description, '. With') > 0
                         THEN substr(description, 1, instr(description, '. With'))
                         ELSE description END
                FROM analysis_cache;
                DROP TABLE analysis_cache;
                """;
            command.ExecuteNonQuery();
        }

        public string? Get(string photoPath, string stage, string modelVersion, string paramsHash, DateTime lastWriteUtc, long length)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT result FROM stage_results
                WHERE photo_path = $path AND stage = $stage AND model_version = $model
                  AND params_hash = $params AND last_write_ticks = $ticks AND length = $length
                """;
            command.Parameters.AddWithValue("$path", photoPath);
            command.Parameters.AddWithValue("$stage", stage);
            command.Parameters.AddWithValue("$model", modelVersion);
            command.Parameters.AddWithValue("$params", paramsHash);
            command.Parameters.AddWithValue("$ticks", lastWriteUtc.Ticks);
            command.Parameters.AddWithValue("$length", length);
            return command.ExecuteScalar() as string;
        }

        public void Store(string photoPath, string stage, string modelVersion, string paramsHash, DateTime lastWriteUtc, long length, string result)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                INSERT INTO stage_results (photo_path, stage, model_version, params_hash, last_write_ticks, length, result)
                VALUES ($path, $stage, $model, $params, $ticks, $length, $result)
                ON CONFLICT(photo_path, stage, model_version) DO UPDATE SET
                    params_hash = $params,
                    last_write_ticks = $ticks, length = $length, result = $result
                """;
            command.Parameters.AddWithValue("$path", photoPath);
            command.Parameters.AddWithValue("$stage", stage);
            command.Parameters.AddWithValue("$model", modelVersion);
            command.Parameters.AddWithValue("$params", paramsHash);
            command.Parameters.AddWithValue("$ticks", lastWriteUtc.Ticks);
            command.Parameters.AddWithValue("$length", length);
            command.Parameters.AddWithValue("$result", result);
            command.ExecuteNonQuery();
        }

        public int Prune(IReadOnlyCollection<string> existingPaths)
        {
            var existing = new HashSet<string>(existingPaths);
            var stale = new List<string>();
            using (var select = _connection.CreateCommand())
            {
                select.CommandText = "SELECT DISTINCT photo_path FROM stage_results";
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
                delete.CommandText = "DELETE FROM stage_results WHERE photo_path = $path";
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

        public void Dispose() => _connection.Dispose();
    }
}
