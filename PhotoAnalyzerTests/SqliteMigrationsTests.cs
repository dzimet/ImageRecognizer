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
            Assert.Equal(1L, Convert.ToInt64(command.ExecuteScalar()));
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
