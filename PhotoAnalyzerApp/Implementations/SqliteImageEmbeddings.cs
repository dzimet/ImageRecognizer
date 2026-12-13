using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;
using PhotoAnalyzer.Interfaces;

namespace PhotoAnalyzer.Implementations
{
    public sealed class SqliteImageEmbeddings : IImageEmbeddings, IDisposable
    {
        private readonly SqliteConnection _connection;

        public SqliteImageEmbeddings(string databasePath)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(databasePath));
            if (directory != null) Directory.CreateDirectory(directory);

            _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString());
            _connection.Open();

            using var command = _connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS image_embeddings (
                    photo_path TEXT NOT NULL,
                    model_version TEXT NOT NULL,
                    last_write_ticks INTEGER NOT NULL,
                    length INTEGER NOT NULL,
                    embedding BLOB NOT NULL,
                    PRIMARY KEY (photo_path, model_version)
                );
                """;
            command.ExecuteNonQuery();

            SqliteMigrations.Ensure(_connection, databasePath);
        }

        public float[]? Get(string photoPath, string modelVersion, DateTime lastWriteUtc, long length)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT embedding FROM image_embeddings
                WHERE photo_path = $path AND model_version = $model
                  AND last_write_ticks = $ticks AND length = $length
                """;
            command.Parameters.AddWithValue("$path", photoPath);
            command.Parameters.AddWithValue("$model", modelVersion);
            command.Parameters.AddWithValue("$ticks", lastWriteUtc.Ticks);
            command.Parameters.AddWithValue("$length", length);
            var blob = command.ExecuteScalar() as byte[];
            return blob == null ? null : ToFloats(blob);
        }

        public void Upsert(string photoPath, string modelVersion, DateTime lastWriteUtc, long length, float[] embedding)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                INSERT INTO image_embeddings (photo_path, model_version, last_write_ticks, length, embedding)
                VALUES ($path, $model, $ticks, $length, $emb)
                ON CONFLICT(photo_path, model_version) DO UPDATE SET
                    last_write_ticks = $ticks, length = $length, embedding = $emb
                """;
            command.Parameters.AddWithValue("$path", photoPath);
            command.Parameters.AddWithValue("$model", modelVersion);
            command.Parameters.AddWithValue("$ticks", lastWriteUtc.Ticks);
            command.Parameters.AddWithValue("$length", length);
            command.Parameters.AddWithValue("$emb", MemoryMarshal.AsBytes(embedding.AsSpan()).ToArray());
            command.ExecuteNonQuery();
        }

        public IReadOnlyDictionary<string, float[]> GetAll(string modelVersion)
        {
            var result = new Dictionary<string, float[]>();
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT photo_path, embedding FROM image_embeddings WHERE model_version = $model";
            command.Parameters.AddWithValue("$model", modelVersion);
            using var reader = command.ExecuteReader();
            while (reader.Read())
                result[reader.GetString(0)] = ToFloats(reader.GetFieldValue<byte[]>(1));
            return result;
        }

        public int Prune(IReadOnlyCollection<string> existingPaths)
        {
            var existing = new HashSet<string>(existingPaths);
            var stale = new List<string>();
            using (var select = _connection.CreateCommand())
            {
                select.CommandText = "SELECT photo_path FROM image_embeddings";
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
                delete.CommandText = "DELETE FROM image_embeddings WHERE photo_path = $path";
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

        private static float[] ToFloats(byte[] blob)
        {
            var values = new float[blob.Length / sizeof(float)];
            MemoryMarshal.Cast<byte, float>(blob.AsSpan()).CopyTo(values);
            return values;
        }

        public void Dispose() => _connection.Dispose();
    }
}
