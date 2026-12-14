using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;
using PhotoAnalyzer.Implementations;
using PhotoAnalyzer.Models;

public class SqliteFaceRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteFaceRepository _repo;

    private static readonly float[] EmbA = FaceMath.L2Normalize(new[] { 1f, 2f, 3f, 4f });
    private static readonly float[] EmbB = FaceMath.L2Normalize(new[] { -3f, 1f, 0.5f, 0f });
    private static readonly float[] EmbC = FaceMath.L2Normalize(new[] { 1f, 2f, 3f, 4.5f });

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

    [Fact]
    public void Recluster_GroupsSimilarUnmatchedFaces_KeepsMatchedFacesOutOfClusters()
    {
        _repo.Enroll("Alice", "/photos/a.jpg", EmbA);
        _repo.ReplacePhotoFaces("/p1.jpg", new[] { Detected(EmbA, null) });
        _repo.ReplacePhotoFaces("/p2.jpg", new[] { Detected(EmbC, null, 20) });
        _repo.ReplacePhotoFaces("/p3.jpg", new[] { Detected(EmbB, new PersonMatch("Alice", 0.9f), 40) });

        Assert.Equal(2, _repo.Recluster(0.45));

        var cluster = Assert.Single(_repo.GetClusters());
        Assert.Equal(2, cluster.Faces.Count);
        Assert.Contains(cluster.Faces, f => f.PhotoPath == "/p1.jpg");
        Assert.Contains(cluster.Faces, f => f.PhotoPath == "/p2.jpg");
        Assert.Equal(cluster.Id, _repo.GetClusters()[0].Id);
    }

    [Fact]
    public void GetClusters_OrdersBySizeThenId_ClusterIdIsLowestMemberId()
    {
        _repo.ReplacePhotoFaces("/p1.jpg", new[] { Detected(EmbA, null) });
        _repo.ReplacePhotoFaces("/p2.jpg", new[] { Detected(EmbC, null, 10) });
        _repo.ReplacePhotoFaces("/p3.jpg", new[] { Detected(EmbB, null, 20) });

        _repo.Recluster(0.45);
        var clusters = _repo.GetClusters();

        Assert.Equal(2, clusters.Count);
        Assert.Equal(2, clusters[0].Faces.Count);
        Assert.Single(clusters[1].Faces);
        Assert.Equal(clusters[0].Faces[0].Id, clusters[0].Id);
    }

    [Fact]
    public void RematchUnmatched_MatchesAgainstNewTemplate_ReturnsAffectedPhotos()
    {
        _repo.ReplacePhotoFaces("/p1.jpg", new[] { Detected(EmbA, null) });
        _repo.ReplacePhotoFaces("/p2.jpg", new[] { Detected(EmbC, null, 10) });
        _repo.Recluster(0.45);

        _repo.Enroll("Bob", "/p1.jpg#face1", EmbA);
        var affected = _repo.RematchUnmatched(0.45);

        Assert.Contains("/p1.jpg", affected);
        Assert.Contains("/p2.jpg", affected);
        Assert.Equal(2, affected.Count);
        Assert.Empty(_repo.GetUnmatchedFaces(10));
        Assert.Equal(2, _repo.FindPersonPhotos("Bob").Count);
    }

    [Fact]
    public void SuggestForCluster_BlendsTemporalLocalityFromPhotoMetadata()
    {
        var shoot = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);
        // Same template for both, so face evidence ties; only time separates them.
        // A below-1 cluster face keeps headroom for the temporal nudge to land.
        _repo.Enroll("Near", "/ref/near", EmbA);
        _repo.Enroll("Far", "/ref/far", EmbA);
        _repo.ReplacePhotoFaces("/near.jpg", new[] { Detected(EmbA, new PersonMatch("Near", 0.9f)) });
        _repo.ReplacePhotoFaces("/far.jpg", new[] { Detected(EmbA, new PersonMatch("Far", 0.9f)) });

        using (var setup = new SqliteConnection($"Data Source={_dbPath}"))
        {
            setup.Open();
            using var ddl = setup.CreateCommand();
            ddl.CommandText = "CREATE TABLE IF NOT EXISTS photo_metadata (photo_path TEXT PRIMARY KEY, taken_at_ticks INTEGER);";
            ddl.ExecuteNonQuery();
            InsertTime(setup, "/near.jpg", shoot);
            InsertTime(setup, "/far.jpg", shoot.AddDays(-365));
            InsertTime(setup, "/c1.jpg", shoot);
        }

        var ranked = _repo.SuggestForCluster(new[] { ("/c1.jpg", new[] { 1f, 1f, 1f, 1f }) }, 2);

        Assert.Equal(new[] { "Near", "Far" }, ranked.Select(r => r.Name));
        Assert.Equal(ranked[0].Similarity, ranked[1].Similarity, 5);
        Assert.True(ranked[0].Similarity < 0.99); // face evidence genuinely leaves room
        Assert.True(ranked[0].TemporalScore > 0.9);
        Assert.Equal(0.0, ranked[1].TemporalScore, 5);
        Assert.True(ranked[0].Confidence > ranked[1].Confidence + 0.005);
    }

    [Fact]
    public void SuggestForCluster_WithoutPhotoMetadata_DegradesToSimilarity()
    {
        _repo.Enroll("Alice", "/a", EmbA);
        _repo.Enroll("Bob", "/b", EmbB);

        var ranked = _repo.SuggestForCluster(new[] { ("/c", EmbA) }, 2);

        Assert.Equal(new[] { "Alice", "Bob" }, ranked.Select(r => r.Name));
        Assert.All(ranked, s => Assert.Equal(s.Similarity, s.Confidence, 5));
    }

    private static void InsertTime(SqliteConnection connection, string path, DateTime takenAt)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT OR REPLACE INTO photo_metadata (photo_path, taken_at_ticks) VALUES ($p, $t)";
        command.Parameters.AddWithValue("$p", path);
        command.Parameters.AddWithValue("$t", takenAt.Ticks);
        command.ExecuteNonQuery();
    }

    [Fact]
    public void LegacyDatabaseWithoutClusterColumn_IsMigratedOnOpen()
    {
        var legacyPath = Path.Combine(Path.GetTempPath(), $"faces_legacy_{Guid.NewGuid():N}.db");
        try
        {
            using (var setup = new SqliteConnection($"Data Source={legacyPath}"))
            {
                setup.Open();
                using var cmd = setup.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE people (id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE);
                    CREATE TABLE templates (id INTEGER PRIMARY KEY, person_id INTEGER NOT NULL, embedding BLOB NOT NULL, source_path TEXT, model_version TEXT NOT NULL);
                    CREATE TABLE faces (id INTEGER PRIMARY KEY, photo_path TEXT NOT NULL, x REAL NOT NULL, y REAL NOT NULL, w REAL NOT NULL, h REAL NOT NULL, score REAL NOT NULL, embedding BLOB NOT NULL, landmarks BLOB, person_id INTEGER NULL, similarity REAL NULL, model_version TEXT NOT NULL);
                    INSERT INTO faces (photo_path, x, y, w, h, score, embedding, model_version)
                    VALUES ('/p1.jpg', 0, 0, 10, 10, 0.9, $emb, 'buffalo_l');
                    """;
                cmd.Parameters.AddWithValue("$emb", MemoryMarshal.AsBytes(EmbA.AsSpan()).ToArray());
                cmd.ExecuteNonQuery();
            }

            Assert.Equal(1, new SqliteFaceRepository(legacyPath).Recluster(0.45));

            using var reopened = new SqliteFaceRepository(legacyPath);
            var cluster = Assert.Single(reopened.GetClusters());
            Assert.Equal("/p1.jpg", cluster.Faces[0].PhotoPath);
        }
        finally
        {
            File.Delete(legacyPath);
        }
    }
}
