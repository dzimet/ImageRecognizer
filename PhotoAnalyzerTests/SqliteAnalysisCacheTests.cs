using PhotoAnalyzer.Implementations;

public class SqliteAnalysisCacheTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteAnalysisCache _cache;

    private static readonly DateTime T = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

    public SqliteAnalysisCacheTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"cache_test_{Guid.NewGuid():N}.db");
        _cache = new SqliteAnalysisCache(_dbPath);
    }

    public void Dispose()
    {
        _cache.Dispose();
        File.Delete(_dbPath);
    }

    [Fact]
    public void Store_ThenGet_ReturnsDescription()
    {
        _cache.Store("/photos/a.jpg", T, 1024, 0.10, "This photo shows dog (93%).");
        Assert.Equal("This photo shows dog (93%).", _cache.GetCachedDescription("/photos/a.jpg", T, 1024, 0.10));
    }

    [Fact]
    public void Get_MissingPath_ReturnsNull()
    {
        Assert.Null(_cache.GetCachedDescription("/photos/nope.jpg", T, 1024, 0.10));
    }

    [Fact]
    public void Get_ModifiedFile_ReturnsNull()
    {
        _cache.Store("/photos/a.jpg", T, 1024, 0.10, "desc");
        Assert.Null(_cache.GetCachedDescription("/photos/a.jpg", T.AddSeconds(1), 1024, 0.10));
        Assert.Null(_cache.GetCachedDescription("/photos/a.jpg", T, 2048, 0.10));
    }

    [Fact]
    public void Get_DifferentMinScore_ReturnsNull()
    {
        _cache.Store("/photos/a.jpg", T, 1024, 0.10, "desc");
        Assert.Null(_cache.GetCachedDescription("/photos/a.jpg", T, 1024, 0.20));
    }

    [Fact]
    public void Store_SamePath_ReplacesEntry()
    {
        _cache.Store("/photos/a.jpg", T, 1024, 0.10, "old");
        _cache.Store("/photos/a.jpg", T, 2048, 0.10, "new");
        Assert.Equal("new", _cache.GetCachedDescription("/photos/a.jpg", T, 2048, 0.10));
    }

    [Fact]
    public void Prune_DeletesMissingPaths_KeepsExisting()
    {
        _cache.Store("/photos/keep.jpg", T, 10, 0.10, "kept");
        _cache.Store("/photos/gone.jpg", T, 10, 0.10, "stale");

        Assert.Equal(1, _cache.Prune(new[] { "/photos/keep.jpg" }));
        Assert.Equal("kept", _cache.GetCachedDescription("/photos/keep.jpg", T, 10, 0.10));
        Assert.Null(_cache.GetCachedDescription("/photos/gone.jpg", T, 10, 0.10));
        Assert.Equal(0, _cache.Prune(new[] { "/photos/keep.jpg" }));
    }

    [Fact]
    public void Remove_DeletesListedPaths()
    {
        _cache.Store("/a.jpg", T, 10, 0.10, "a");
        _cache.Store("/b.jpg", T, 10, 0.10, "b");

        Assert.Equal(1, _cache.Remove(new[] { "/a.jpg" }));
        Assert.Null(_cache.GetCachedDescription("/a.jpg", T, 10, 0.10));
        Assert.Equal("b", _cache.GetCachedDescription("/b.jpg", T, 10, 0.10));
        Assert.Equal(0, _cache.Remove(System.Array.Empty<string>()));
    }
}
