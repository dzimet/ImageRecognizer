using PhotoAnalyzer.Implementations;
using PhotoAnalyzer.Models;

public class SqliteFaceRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteFaceRepository _repo;

    private static readonly float[] EmbA = FaceMath.L2Normalize(new[] { 1f, 2f, 3f, 4f });
    private static readonly float[] EmbB = FaceMath.L2Normalize(new[] { -3f, 1f, 0.5f, 0f });

    public SqliteFaceRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"faces_test_{Guid.NewGuid():N}.db");
        _repo = new SqliteFaceRepository(_dbPath);
    }

    public void Dispose()
    {
        _repo.Dispose();
        File.Delete(_dbPath);
    }

    private static MatchedFace Detected(float[] embedding, PersonMatch? match, float x = 0) =>
        new(new FaceDetection(x, 0, 10, 10, 0.9f, new float[10]), embedding, match);

    [Fact]
    public void Enroll_ThenMatch_ReturnsPerson()
    {
        _repo.Enroll("Alice", "/photos/a.jpg", EmbA);
        var match = _repo.Match(EmbA, 0.5);
        Assert.NotNull(match);
        Assert.Equal("Alice", match.Name);
        Assert.Equal(1.0f, match.Similarity, 3);
    }

    [Fact]
    public void Match_BelowThreshold_ReturnsNull()
    {
        _repo.Enroll("Alice", "/photos/a.jpg", EmbA);
        Assert.Null(_repo.Match(EmbB, 0.5));
    }

    [Fact]
    public void Enroll_SameSourceTwice_ReplacesTemplate()
    {
        _repo.Enroll("Alice", "/photos/a.jpg", EmbA);
        _repo.Enroll("Alice", "/photos/a.jpg", EmbB);
        Assert.Equal("Alice", _repo.Match(EmbB, 0.5)?.Name);
        Assert.Null(_repo.Match(EmbA, 0.5));
    }

    [Fact]
    public void RankedCandidates_OrdersBySimilarityPerPerson()
    {
        _repo.Enroll("Alice", "/photos/a.jpg", EmbA);
        _repo.Enroll("Bob", "/photos/b.jpg", EmbB);
        var ranked = _repo.RankedCandidates(EmbB, 2);
        Assert.Equal(new[] { "Bob", "Alice" }, ranked.Select(r => r.Name));
    }

    [Fact]
    public void ReplacePhotoFaces_StoresAllFaces_AndReplacesOnSecondCall()
    {
        _repo.Enroll("Alice", "/photos/a.jpg", EmbA);
        _repo.ReplacePhotoFaces("/photos/group.jpg", new[]
        {
            Detected(EmbA, new PersonMatch("Alice", 0.9f), 0),
            Detected(EmbB, null, 30),
            Detected(EmbB, null, 60),
        });
        Assert.Equal(2, _repo.GetUnmatchedFaces(10).Count(f => f.PhotoPath == "/photos/group.jpg"));

        _repo.ReplacePhotoFaces("/photos/group.jpg", Array.Empty<MatchedFace>());
        Assert.DoesNotContain(_repo.GetUnmatchedFaces(10), f => f.PhotoPath == "/photos/group.jpg");
    }

    [Fact]
    public void FindPersonPhotos_ReturnsMatchingPhotoWithBestSimilarity()
    {
        _repo.Enroll("Alice", "/photos/a.jpg", EmbA);
        _repo.ReplacePhotoFaces("/photos/group.jpg", new[]
        {
            Detected(EmbA, new PersonMatch("Alice", 0.7f)),
            Detected(EmbB, null, 30),
        });
        _repo.ReplacePhotoFaces("/photos/other.jpg", new[] { Detected(EmbB, null) });

        var photos = _repo.FindPersonPhotos("Alice");
        var photo = Assert.Single(photos);
        Assert.Equal("/photos/group.jpg", photo.PhotoPath);
        Assert.Equal(0.7f, photo.Similarity, 3);
    }

    [Fact]
    public void DeletePerson_RemovesPersonAndUnassignsFaces()
    {
        _repo.Enroll("Alice", "/photos/a.jpg", EmbA);
        _repo.ReplacePhotoFaces("/photos/self.jpg", new[] { Detected(EmbA, new PersonMatch("Alice", 1.0f)) });

        Assert.True(_repo.DeletePerson("Alice"));
        Assert.False(_repo.DeletePerson("Alice"));
        Assert.Empty(_repo.GetPeople());
        Assert.Null(_repo.Match(EmbA, 0.5));
        Assert.Contains(_repo.GetUnmatchedFaces(10), f => f.PhotoPath == "/photos/self.jpg");
    }

    [Fact]
    public void PrunePhotos_DeletesFacesOfMissingPhotos_KeepsPeopleAndTemplates()
    {
        _repo.Enroll("Alice", "/photos/a.jpg", EmbA);
        _repo.ReplacePhotoFaces("/photos/a.jpg", new[] { Detected(EmbA, new PersonMatch("Alice", 1.0f)) });
        _repo.ReplacePhotoFaces("/photos/gone.jpg", new[] { Detected(EmbB, null) });

        Assert.Equal(1, _repo.PrunePhotos(new[] { "/photos/a.jpg" }));
        Assert.Equal(0, _repo.PrunePhotos(new[] { "/photos/a.jpg" }));

        Assert.DoesNotContain(_repo.GetUnmatchedFaces(10), f => f.PhotoPath == "/photos/gone.jpg");
        Assert.Equal("Alice", _repo.Match(EmbA, 0.5)?.Name);
    }
}
