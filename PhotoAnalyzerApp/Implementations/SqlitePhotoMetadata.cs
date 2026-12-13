using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;

namespace PhotoAnalyzer.Implementations
{
    public record PhotoMetadataRow(string PhotoPath, DateTime? TakenAt, double? Latitude, double? Longitude, string? CameraMake, string? CameraModel);

    public sealed class SqlitePhotoMetadata : IDisposable
    {
        private readonly SqliteConnection _connection;

        public SqlitePhotoMetadata(string databasePath)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(databasePath));
            if (directory != null) Directory.CreateDirectory(directory);

            _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString());
            _connection.Open();

            using var command = _connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS photo_metadata (
                    photo_path TEXT PRIMARY KEY,
                    last_write_ticks INTEGER NOT NULL,
                    length INTEGER NOT NULL,
                    taken_at_ticks INTEGER,
                    lat REAL,
                    lon REAL,
                    camera_make TEXT,
                    camera_model TEXT
                );
                """;
            command.ExecuteNonQuery();
        }

        public bool IsCurrent(string photoPath, DateTime lastWriteUtc, long length)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT 1 FROM photo_metadata WHERE photo_path = $path AND last_write_ticks = $ticks AND length = $length";
            command.Parameters.AddWithValue("$path", photoPath);
            command.Parameters.AddWithValue("$ticks", lastWriteUtc.Ticks);
            command.Parameters.AddWithValue("$length", length);
            return command.ExecuteScalar() != null;
        }

        public void Upsert(string photoPath, PhotoExif? exif, DateTime lastWriteUtc, long length)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                INSERT INTO photo_metadata (photo_path, last_write_ticks, length, taken_at_ticks, lat, lon, camera_make, camera_model)
                VALUES ($path, $ticks, $length, $taken, $lat, $lon, $make, $model)
                ON CONFLICT(photo_path) DO UPDATE SET
                    last_write_ticks = excluded.last_write_ticks,
                    length = excluded.length,
                    taken_at_ticks = excluded.taken_at_ticks,
                    lat = excluded.lat,
                    lon = excluded.lon,
                    camera_make = excluded.camera_make,
                    camera_model = excluded.camera_model
                """;
            command.Parameters.AddWithValue("$path", photoPath);
            command.Parameters.AddWithValue("$ticks", lastWriteUtc.Ticks);
            command.Parameters.AddWithValue("$length", length);
            command.Parameters.AddWithValue("$taken", (object?)exif?.TakenAt?.Ticks ?? DBNull.Value);
            command.Parameters.AddWithValue("$lat", (object?)exif?.Latitude ?? DBNull.Value);
            command.Parameters.AddWithValue("$lon", (object?)exif?.Longitude ?? DBNull.Value);
            command.Parameters.AddWithValue("$make", (object?)exif?.CameraMake ?? DBNull.Value);
            command.Parameters.AddWithValue("$model", (object?)exif?.CameraModel ?? DBNull.Value);
            command.ExecuteNonQuery();
        }

        public IReadOnlyList<PhotoMetadataRow> Filter(DateTime? afterUtc, DateTime? beforeUtc, GeoPlace.Place? place)
        {
            var results = new List<PhotoMetadataRow>();
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT photo_path, taken_at_ticks, lat, lon, camera_make, camera_model FROM photo_metadata";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var takenTicks = reader.IsDBNull(1) ? (long?)null : reader.GetInt64(1);
                var lat = reader.IsDBNull(2) ? (double?)null : reader.GetDouble(2);
                var lon = reader.IsDBNull(3) ? (double?)null : reader.GetDouble(3);

                if (afterUtc != null && (takenTicks == null || takenTicks < afterUtc.Value.Ticks)) continue;
                if (beforeUtc != null && (takenTicks == null || takenTicks > beforeUtc.Value.Ticks)) continue;
                if (place != null && (lat == null || lon == null || !GeoPlace.Within(lat.Value, lon.Value, place))) continue;

                results.Add(new PhotoMetadataRow(
                    reader.GetString(0),
                    takenTicks.HasValue ? new DateTime(takenTicks.Value, DateTimeKind.Unspecified) : null,
                    lat, lon,
                    reader.IsDBNull(4) ? null : reader.GetString(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5)));
            }
            return results;
        }

        public int Count()
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM photo_metadata";
            return Convert.ToInt32(command.ExecuteScalar());
        }

        public int Prune(IEnumerable<string> livePhotoPaths)
        {
            var live = new HashSet<string>(livePhotoPaths);
            var stale = new List<string>();
            using (var read = _connection.CreateCommand())
            {
                read.CommandText = "SELECT photo_path FROM photo_metadata";
                using var reader = read.ExecuteReader();
                while (reader.Read())
                {
                    var path = reader.GetString(0);
                    if (!live.Contains(path)) stale.Add(path);
                }
            }
            using (var delete = _connection.CreateCommand())
            {
                delete.CommandText = "DELETE FROM photo_metadata WHERE photo_path = $path";
                var param = delete.Parameters.Add("$path", SqliteType.Text);
                foreach (var path in stale)
                {
                    param.Value = path;
                    delete.ExecuteNonQuery();
                }
            }
            return stale.Count;
        }

        public void Dispose() => _connection.Dispose();
    }
}
