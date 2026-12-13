using System;
using System.IO;
using Microsoft.Data.Sqlite;
using PhotoAnalyzer.Implementations;
using Xunit;

public class SqliteMigrationsTests : IDisposable
{
    private readonly string _dir;
    private readonly string _dbPath;

    public SqliteMigrationsTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "photokeys-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "photo.jpg"), "x");
        _dbPath = Path.Combine(_dir, "faces.db");
    }

    [Fact]
    public void PhotoKeysNormalizeIsIdempotentAndAbsolute()
    {
        var once = PhotoKeys.Normalize(Path.Combine(_dir, "photo.jpg"));
        Assert.True(Path.IsPathRooted(once));
        Assert.Equal(once, PhotoKeys.Normalize(once));
    }

    [Fact]
    public void StageCacheNormalizesRelativeKeysResolvedViaAlbumDir()
    {
        using (var seed = new SqliteStageCache(_dbPath)) { }

        InsertRow("stage_results", "photo.jpg");

        using (new SqliteStageCache(_dbPath)) { }

        Assert.Equal(new[] { Path.Combine(_dir, "photo.jpg") }, SelectPhotoPaths("stage_results"));
        using (var connection = OpenRaw())
        {
            var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version";
            Assert.Equal(2L, Convert.ToInt64(command.ExecuteScalar()));
        }
    }

    [Fact]
    public void EmbeddingsNormalizesRelativeKeys()
    {
        using (var seed = new SqliteImageEmbeddings(_dbPath)) { }

        InsertRow("image_embeddings", "photo.jpg");

        using (new SqliteImageEmbeddings(_dbPath)) { }

        Assert.Equal(new[] { Path.Combine(_dir, "photo.jpg") }, SelectPhotoPaths("image_embeddings"));
    }

    [Fact]
    public void V1DatabasesGetRebuiltWithCompositeKeysAndKeepRows()
    {
        using (var connection = OpenRaw())
        {
            var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE image_embeddings (
                    photo_path TEXT PRIMARY KEY,
                    model_version TEXT NOT NULL,
                    last_write_ticks INTEGER NOT NULL,
                    length INTEGER NOT NULL,
                    embedding BLOB NOT NULL
                );
                CREATE TABLE stage_results (
                    photo_path TEXT NOT NULL,
                    stage TEXT NOT NULL,
                    model_version TEXT NOT NULL,
                    params_hash TEXT NOT NULL,
                    last_write_ticks INTEGER NOT NULL,
                    length INTEGER NOT NULL,
                    result TEXT NOT NULL,
                    PRIMARY KEY (photo_path, stage)
                );
                INSERT INTO image_embeddings VALUES ('/p/a.jpg', 'clip-v1', 0, 1, x'0000003F');
                INSERT INTO stage_results VALUES ('/p/a.jpg', 'scene', 'mobilenet-v1', 'h', 0, 1, 'a lake');
                PRAGMA user_version = 1;
                """;
            command.ExecuteNonQuery();
        }

        using (var embeddings = new SqliteImageEmbeddings(_dbPath))
        using (var cache = new SqliteStageCache(_dbPath))
        {
            Assert.True(embeddings.GetAll("clip-v1").ContainsKey("/p/a.jpg"));
            Assert.NotNull(cache.Get("/p/a.jpg", "scene", "mobilenet-v1", "h", new DateTime(0, DateTimeKind.Utc), 1));

            embeddings.Upsert("/p/a.jpg", "clip-v2", new DateTime(0, DateTimeKind.Utc), 1, new[] { 1.0f });
            cache.Store("/p/a.jpg", "scene", "mobilenet-v2", "h", new DateTime(0, DateTimeKind.Utc), 1, "a river");

            Assert.True(embeddings.GetAll("clip-v1").ContainsKey("/p/a.jpg"));
            Assert.True(embeddings.GetAll("clip-v2").ContainsKey("/p/a.jpg"));
            Assert.Equal("a lake", cache.Get("/p/a.jpg", "scene", "mobilenet-v1", "h", new DateTime(0, DateTimeKind.Utc), 1));
            Assert.Equal("a river", cache.Get("/p/a.jpg", "scene", "mobilenet-v2", "h", new DateTime(0, DateTimeKind.Utc), 1));
        }

        using (var connection = OpenRaw())
        {
            var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version";
            Assert.Equal(2L, Convert.ToInt64(command.ExecuteScalar()));
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE name LIKE '%_v1old'";
            Assert.Equal(0L, Convert.ToInt64(command.ExecuteScalar()));
        }
    }

    [Fact]
    public void FreshDatabasesComeUpAtV2WithoutRebuild()
    {
        using (new SqliteImageEmbeddings(_dbPath)) { }

        using (var connection = OpenRaw())
        {
            var command = connection.CreateCommand();
            command.CommandText = "SELECT sql FROM sqlite_master WHERE name = 'image_embeddings'";
            Assert.Contains("PRIMARY KEY (photo_path, model_version)", (string)command.ExecuteScalar()!);
        }
    }

    [Fact]
    public void FacesNormalizesRelativeKeys()
    {
        using (var seed = new SqliteFaceRepository(_dbPath)) { }

        InsertRow("faces", "photo.jpg");

        using (new SqliteFaceRepository(_dbPath)) { }

        Assert.Equal(new[] { Path.Combine(_dir, "photo.jpg") }, SelectPhotoPaths("faces"));
    }

    [Fact]
    public void UnresolvableRelativeKeysAreLeftForPrune()
    {
        using (var seed = new SqliteStageCache(_dbPath)) { }

        InsertRow("stage_results", "does-not-exist.jpg");

        using (new SqliteStageCache(_dbPath)) { }

        Assert.Equal(new[] { "does-not-exist.jpg" }, SelectPhotoPaths("stage_results"));
    }

    [Fact]
    public void NormalizationIsIdempotentAcrossReopens()
    {
        using (var seed = new SqliteStageCache(_dbPath)) { }

        InsertRow("stage_results", "photo.jpg");

        for (var i = 0; i < 3; i++)
            using (new SqliteStageCache(_dbPath)) { }

        Assert.Equal(new[] { Path.Combine(_dir, "photo.jpg") }, SelectPhotoPaths("stage_results"));
    }

    // The stores' DDL differs; keep it to a minimal column set that exists in each table
    // and is enough to observe the photo_path rewrite.
    private void InsertRow(string table, string photoPath)
    {
        using var connection = OpenRaw();
        var command = connection.CreateCommand();
        command.CommandText = table switch
        {
            "stage_results" => "INSERT INTO stage_results (photo_path, stage, model_version, params_hash, last_write_ticks, length, result) VALUES ($p, 'scene', 'v', 'h', 0, 1, 'r')",
            "image_embeddings" => "INSERT INTO image_embeddings (photo_path, model_version, last_write_ticks, length, embedding) VALUES ($p, 'v', 0, 1, x'00')",
            "faces" => "INSERT INTO faces (photo_path, x, y, w, h, score, embedding, model_version) VALUES ($p, 0, 0, 1, 1, 0.9, x'00', 'v')",
            _ => throw new ArgumentOutOfRangeException(nameof(table)),
        };
        command.Parameters.AddWithValue("$p", photoPath);
        command.ExecuteNonQuery();
    }

    private string[] SelectPhotoPaths(string table)
    {
        using var connection = OpenRaw();
        var command = connection.CreateCommand();
        command.CommandText = $"SELECT photo_path FROM {table} ORDER BY photo_path";
        using var reader = command.ExecuteReader();
        var paths = new System.Collections.Generic.List<string>();
        while (reader.Read()) paths.Add(reader.GetString(0));
        return paths.ToArray();
    }

    private SqliteConnection OpenRaw()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _dbPath }.ToString());
        connection.Open();
        return connection;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}
