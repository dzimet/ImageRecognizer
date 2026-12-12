using PhotoAnalyzer.Implementations;

public class SqliteImageEmbeddingsTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteImageEmbeddings _store;

    private static readonly DateTime T = new DateTime(2026, 12, 12, 9, 0, 0, DateTimeKind.Utc);

    public SqliteImageEmbeddingsTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"embeddings_test_{Guid.NewGuid():N}.db");
        _store = new SqliteImageEmbeddings(_dbPath);
    }

    public void Dispose()
    {
        _store.Dispose();
        File.Delete(_dbPath);
    }

    [Fact]
    public void Upsert_ThenGet_PreservesFloats()
    {
        var embedding = new float[] { 0.1f, -0.2f, 1e-8f, 1234.5f };
        _store.Upsert("/photos/a.jpg", "clip-vit-base-patch16", T, 1024, embedding);

        Assert.Equal(embedding, _store.Get("/photos/a.jpg", "clip-vit-base-patch16", T, 1024));
    }

    [Fact]
    public void Get_StaleVersionOrMtime_ReturnsNull()
    {
        _store.Upsert("/photos/a.jpg", "clip-vit-base-patch16", T, 1024, new float[] { 1f });
        Assert.Null(_store.Get("/photos/a.jpg", "other-model", T, 1024));
        Assert.Null(_store.Get("/photos/a.jpg", "clip-vit-base-patch16", T.AddSeconds(1), 1024));
        Assert.Null(_store.Get("/photos/a.jpg", "clip-vit-base-patch16", T, 2048));
        Assert.Null(_store.Get("/photos/missing.jpg", "clip-vit-base-patch16", T, 1024));
    }

    [Fact]
    public void Upsert_SamePath_ReplacesRow()
    {
        _store.Upsert("/photos/a.jpg", "clip-vit-base-patch16", T, 1024, new float[] { 1f, 2f });
        _store.Upsert("/photos/a.jpg", "clip-vit-base-patch16", T, 2048, new float[] { 3f, 4f });

        Assert.Null(_store.Get("/photos/a.jpg", "clip-vit-base-patch16", T, 1024));
        Assert.Equal(new float[] { 3f, 4f }, _store.Get("/photos/a.jpg", "clip-vit-base-patch16", T, 2048));
    }

    [Fact]
    public void GetAll_OnlyReturnsCurrentModel()
    {
        _store.Upsert("/photos/a.jpg", "clip-vit-base-patch16", T, 10, new float[] { 1f });
        _store.Upsert("/photos/b.jpg", "clip-vit-base-patch16", T, 10, new float[] { 2f });
        _store.Upsert("/photos/c.jpg", "siglip-base", T, 10, new float[] { 3f });

        var all = _store.GetAll("clip-vit-base-patch16");
        Assert.Equal(new[] { "/photos/a.jpg", "/photos/b.jpg" }, all.Keys.OrderBy(k => k));
        Assert.Equal(new float[] { 1f }, all["/photos/a.jpg"]);
    }

    [Fact]
    public void Prune_DeletesMissingPaths()
    {
        _store.Upsert("/photos/keep.jpg", "clip-vit-base-patch16", T, 10, new float[] { 1f });
        _store.Upsert("/photos/gone.jpg", "clip-vit-base-patch16", T, 10, new float[] { 2f });

        Assert.Equal(1, _store.Prune(new[] { "/photos/keep.jpg" }));
        Assert.NotNull(_store.Get("/photos/keep.jpg", "clip-vit-base-patch16", T, 10));
        Assert.Null(_store.Get("/photos/gone.jpg", "clip-vit-base-patch16", T, 10));
        Assert.Equal(0, _store.Prune(new[] { "/photos/keep.jpg" }));
    }
}
