using Microsoft.Data.Sqlite;
using PhotoAnalyzer.Implementations;

public class SqliteStageCacheTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStageCache _cache;

    private static readonly DateTime T = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

    public SqliteStageCacheTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"stagecache_test_{Guid.NewGuid():N}.db");
        _cache = new SqliteStageCache(_dbPath);
    }

    public void Dispose()
    {
        _cache.Dispose();
        File.Delete(_dbPath);
    }

    [Fact]
    public void DatabaseUsesWalJournalForThroughput()
    {
        // WAL persists in the db header, so a fresh connection sees it even after the
        // store's own connection closed. Guards the P3-2 fsync-reduction profile.
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _dbPath }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode;";
        Assert.Equal("wal", (string)command.ExecuteScalar()!);
    }

    [Fact]
    public void Store_ThenGet_ReturnsResult()
    {
        _cache.Store("/photos/a.jpg", SqliteStageCache.SceneStage, "mobilenetv2", "0.1", T, 1024, "This photo shows dog (93%).");
        Assert.Equal("This photo shows dog (93%).", _cache.Get("/photos/a.jpg", SqliteStageCache.SceneStage, "mobilenetv2", "0.1", T, 1024));
    }

    [Fact]
    public void Get_MissingPath_ReturnsNull()
    {
        Assert.Null(_cache.Get("/photos/nope.jpg", SqliteStageCache.SceneStage, "mobilenetv2", "0.1", T, 1024));
    }

    [Fact]
    public void Get_ModifiedFile_ReturnsNull()
    {
        _cache.Store("/photos/a.jpg", SqliteStageCache.SceneStage, "mobilenetv2", "0.1", T, 1024, "desc");
        Assert.Null(_cache.Get("/photos/a.jpg", SqliteStageCache.SceneStage, "mobilenetv2", "0.1", T.AddSeconds(1), 1024));
        Assert.Null(_cache.Get("/photos/a.jpg", SqliteStageCache.SceneStage, "mobilenetv2", "0.1", T, 2048));
    }

    [Fact]
    public void Get_DifferentModelOrParams_ReturnsNull()
    {
        _cache.Store("/photos/a.jpg", SqliteStageCache.SceneStage, "mobilenetv2", "0.1", T, 1024, "desc");
        Assert.Null(_cache.Get("/photos/a.jpg", SqliteStageCache.SceneStage, "clip-vitb16", "0.1", T, 1024));
        Assert.Null(_cache.Get("/photos/a.jpg", SqliteStageCache.SceneStage, "mobilenetv2", "0.2", T, 1024));
    }

    [Fact]
    public void Stages_AreIndependentPerPhoto()
    {
        _cache.Store("/photos/a.jpg", SqliteStageCache.SceneStage, "mobilenetv2", "0.1", T, 1024, "scene text");
        _cache.Store("/photos/a.jpg", SqliteStageCache.FacesStage, "buffalo_l", FaceStageCodec.ParamsHash, T, 1024, "[]");

        Assert.Equal("scene text", _cache.Get("/photos/a.jpg", SqliteStageCache.SceneStage, "mobilenetv2", "0.1", T, 1024));
        Assert.Equal("[]", _cache.Get("/photos/a.jpg", SqliteStageCache.FacesStage, "buffalo_l", FaceStageCodec.ParamsHash, T, 1024));

        _cache.Store("/photos/a.jpg", SqliteStageCache.FacesStage, "buffalo_l", "other-params", T, 1024, "new");
        Assert.Null(_cache.Get("/photos/a.jpg", SqliteStageCache.FacesStage, "buffalo_l", FaceStageCodec.ParamsHash, T, 1024));
        Assert.Equal("scene text", _cache.Get("/photos/a.jpg", SqliteStageCache.SceneStage, "mobilenetv2", "0.1", T, 1024));
    }

    [Fact]
    public void Store_SamePathAndStage_ReplacesEntry()
    {
        _cache.Store("/photos/a.jpg", SqliteStageCache.SceneStage, "mobilenetv2", "0.1", T, 1024, "old");
        _cache.Store("/photos/a.jpg", SqliteStageCache.SceneStage, "mobilenetv2", "0.1", T, 2048, "new");
        Assert.Equal("new", _cache.Get("/photos/a.jpg", SqliteStageCache.SceneStage, "mobilenetv2", "0.1", T, 2048));
    }

    [Fact]
    public void Prune_DeletesAllStagesOfMissingPaths()
    {
        _cache.Store("/photos/keep.jpg", SqliteStageCache.SceneStage, "mobilenetv2", "0.1", T, 10, "kept");
        _cache.Store("/photos/gone.jpg", SqliteStageCache.SceneStage, "mobilenetv2", "0.1", T, 10, "stale scene");
        _cache.Store("/photos/gone.jpg", SqliteStageCache.FacesStage, "buffalo_l", FaceStageCodec.ParamsHash, T, 10, "stale faces");

        Assert.Equal(1, _cache.Prune(new[] { "/photos/keep.jpg" }));
        Assert.Equal("kept", _cache.Get("/photos/keep.jpg", SqliteStageCache.SceneStage, "mobilenetv2", "0.1", T, 10));
        Assert.Null(_cache.Get("/photos/gone.jpg", SqliteStageCache.SceneStage, "mobilenetv2", "0.1", T, 10));
        Assert.Null(_cache.Get("/photos/gone.jpg", SqliteStageCache.FacesStage, "buffalo_l", FaceStageCodec.ParamsHash, T, 10));
    }

    [Fact]
    public void Migration_LegacyAnalysisCacheRowsBecomeSceneStageEntries()
    {
        _cache.Dispose();

        using (var connection = new SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = _dbPath }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE analysis_cache (
                    photo_path TEXT PRIMARY KEY,
                    last_write_ticks INTEGER NOT NULL,
                    length INTEGER NOT NULL,
                    min_score REAL NOT NULL,
                    description TEXT NOT NULL
                );
                INSERT INTO analysis_cache VALUES ('/photos/a.jpg', 638000000000000000, 1024, 0.1, 'This photo shows dog (93%).');
                INSERT INTO analysis_cache VALUES ('/photos/b.jpg', 638000000000000000, 2048, 0.15, 'This photo shows cat (80%). With: Linus.');
                """;
            command.ExecuteNonQuery();
        }

        using var migrated = new SqliteStageCache(_dbPath);

        var legacy = new DateTime(638000000000000000, DateTimeKind.Utc);
        Assert.Equal("This photo shows dog (93%).", migrated.Get("/photos/a.jpg", SqliteStageCache.SceneStage, LocalOnnxImageAnalyzer.ModelVersion, "0.1", legacy, 1024));
        Assert.Equal("This photo shows cat (80%).", migrated.Get("/photos/b.jpg", SqliteStageCache.SceneStage, LocalOnnxImageAnalyzer.ModelVersion, "0.15", legacy, 2048));

        using var check = new SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = _dbPath }.ToString());
        check.Open();
        using var tableCheck = check.CreateCommand();
        tableCheck.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'analysis_cache'";
        Assert.Equal(0L, tableCheck.ExecuteScalar());
    }
}
