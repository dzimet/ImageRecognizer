using Microsoft.Data.Sqlite;
using PhotoAnalyzer.Implementations;
using PhotoAnalyzer.Interfaces;
using PhotoAnalyzer.Models;

public class PeopleCatalogTests : IDisposable
{
    private readonly string _catalogPath;
    private readonly PeopleCatalog _catalog;

    private static readonly float[] EmbA = FaceMath.L2Normalize(new[] { 1f, 2f, 3f, 4f });
    private static readonly float[] EmbB = FaceMath.L2Normalize(new[] { -3f, 1f, 0.5f, 0f });
    private static readonly float[] EmbA2 = FaceMath.L2Normalize(new[] { 1f, 2f, 3f, 4.5f });

    public PeopleCatalogTests()
    {
        _catalogPath = Path.Combine(Path.GetTempPath(), $"people_test_{Guid.NewGuid():N}.db");
        _catalog = new PeopleCatalog(_catalogPath);
    }

    [Fact]
    public void EnrollAndRankPeople()
    {
        _catalog.Enroll("alice", "/photos/a", "/photos/a/p1.jpg#face1", EmbA);
        _catalog.Enroll("bob", "/photos/b", "/photos/b/p2.jpg#face2", EmbB);

        Assert.Equal(new[] { "alice", "bob" }, _catalog.GetPeople());
        var best = _catalog.RankedCandidates(EmbA2, 2);
        Assert.Equal("alice", best[0].Name);
        Assert.NotNull(_catalog.Match(EmbA2, 0.45));
        Assert.Equal("bob", _catalog.Match(EmbB, 0.45)!.Name);
    }

    [Fact]
    public void ReEnrollSameSourceRefReplacesTemplate()
    {
        _catalog.Enroll("alice", "/photos/a", "/photos/a/p1.jpg#face1", EmbA);
        _catalog.Enroll("alice", "/photos/a", "/photos/a/p1.jpg#face1", EmbB);
        Assert.Equal(1, _catalog.TemplateCount());
        var hit = _catalog.Match(EmbB, 0.9);
        Assert.NotNull(hit);
        Assert.Equal("alice", hit!.Name);
        Assert.Null(_catalog.Match(EmbA, 0.9));
    }

    [Fact]
    public void PersonNamesAreCaseInsensitiveIdentity()
    {
        _catalog.Enroll("Alice", "/photos/a", "r1", EmbA);
        _catalog.Enroll("alice", "/photos/a", "r2", EmbB);
        Assert.Single(_catalog.GetPeople());
        Assert.Equal(2, _catalog.TemplateCount());
    }

    [Fact]
    public void DeletePersonRemovesTemplatesAndPeople()
    {
        _catalog.Enroll("alice", "/photos/a", "r1", EmbA);
        Assert.True(_catalog.DeletePerson("ALICE"));
        Assert.Empty(_catalog.GetPeople());
        Assert.Equal(0, _catalog.TemplateCount());
        Assert.False(_catalog.DeletePerson("alice"));
    }

    [Fact]
    public void AliasesRoundTrip()
    {
        _catalog.Enroll("alice", "/photos/a", "r1", EmbA);
        Assert.True(_catalog.SetAliases("alice", "ally, Alicia"));
        var person = Assert.Single(_catalog.GetPeopleWithAliases());
        Assert.Equal("alice", person.Name);
        Assert.Equal(new[] { "ally", "Alicia" }, person.Aliases);
        Assert.False(_catalog.SetAliases("nobody", "x"));
    }

    [Fact]
    public void GetCatalogSummarizesTemplatesAliasesAndSourceAlbums()
    {
        _catalog.Enroll("carol", "/photos/xyz", "r1", EmbA);
        _catalog.Enroll("carol", "/photos/abc", "r2", EmbB);
        _catalog.Enroll("carol", "/photos/abc", "r3", EmbA2);
        _catalog.Enroll("bob", "/photos/abc", "r4", EmbB);
        _catalog.SetAliases("carol", "cc, Carrie");

        var rows = _catalog.GetCatalog();
        Assert.Equal(new[] { "bob", "carol" }, rows.Select(r => r.Name).ToArray());

        var bob = rows[0];
        Assert.Equal(1, bob.Templates);
        Assert.Equal(new[] { PhotoKeys.Normalize("/photos/abc") }, bob.SourceAlbums);
        Assert.Empty(bob.Aliases);

        var carol = rows[1];
        Assert.Equal(3, carol.Templates);
        Assert.Equal(
            new[] { PhotoKeys.Normalize("/photos/abc"), PhotoKeys.Normalize("/photos/xyz") }.OrderBy(x => x).ToArray(),
            carol.SourceAlbums.OrderBy(x => x).ToArray());
        Assert.Equal(new[] { "cc", "Carrie" }, carol.Aliases);
    }

    [Fact]
    public void RepathRewritesProvenancePrefixes()
    {
        var old = Path.Combine(Path.GetTempPath(), "oldalb");
        var moved = Path.Combine(Path.GetTempPath(), "newalb");
        _catalog.Enroll("alice", old, Path.Combine(old, "p1.jpg") + "#face1", EmbA);
        _catalog.Enroll("bob", "/elsewhere/album", "/elsewhere/album/p2.jpg#face1", EmbB);

        Assert.Equal(1, _catalog.Repath(old, moved));

        using var check = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _catalogPath }.ToString());
        check.Open();
        using var cmd = check.CreateCommand();
        cmd.CommandText = "SELECT source_album, source_ref FROM templates WHERE source_album LIKE $p || '%'";
        cmd.Parameters.AddWithValue("$p", moved);
        using var reader = cmd.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal(Path.GetFullPath(moved), reader.GetString(0));
        Assert.StartsWith(Path.GetFullPath(moved), reader.GetString(1));
        Assert.False(reader.Read());
    }

    [Fact]
    public void MergeMovesTemplatesAndAbsorbsNameIntoAliases()
    {
        _catalog.Enroll("Robert", "/photos/a", "r1", EmbA);
        _catalog.Enroll("Bob", "/photos/b", "b1", EmbB);
        _catalog.SetAliases("Robert", "Rob");

        var moved = _catalog.Merge("Bob", "Robert");

        Assert.Equal(1, moved);
        Assert.Equal(new[] { "Robert" }, _catalog.GetPeople());
        Assert.Equal(2, _catalog.TemplateCount());
        var robert = Assert.Single(_catalog.GetPeopleWithAliases());
        Assert.Contains("Bob", robert.Aliases);
        Assert.Contains("Rob", robert.Aliases);
        Assert.Equal("Robert", _catalog.Match(EmbB, 0.45)!.Name);
    }

    [Fact]
    public void MergeRejectsUnknownOrSelfTarget()
    {
        _catalog.Enroll("alice", "/photos/a", "r1", EmbA);
        Assert.Equal(-1, _catalog.Merge("nobody", "alice"));
        Assert.Equal(-1, _catalog.Merge("alice", "ALICE"));
        Assert.Equal(1, _catalog.TemplateCount());
    }

    [Fact]
    public void NoteAlbumIsIdempotentAndNormalized()
    {
        Assert.Empty(_catalog.GetAlbums());
        _catalog.NoteAlbum("/photos/../photos/album2/");
        _catalog.NoteAlbum("/photos/album2");
        Assert.Equal(new[] { PhotoKeys.Normalize("/photos/album2") }, _catalog.GetAlbums());
    }

    [Fact]
    public void DefaultPathIsAppDataShaped()
    {
        var path = PeopleCatalog.DefaultPath();
        Assert.True(Path.IsPathRooted(path));
        Assert.Equal("people.db", Path.GetFileName(path));
        Assert.Equal("photoanalyzer", Path.GetFileName(Path.GetDirectoryName(path)));
    }

    public void Dispose()
    {
        _catalog.Dispose();
        File.Delete(_catalogPath);
    }
}

public class CatalogFaceRepositoryTests : IDisposable
{
    private readonly string _albumDir;
    private readonly string _catalogPath;
    private readonly SqliteFaceRepository _album;
    private readonly PeopleCatalog _catalog;
    private readonly CatalogFaceRepository _repo;

    private static readonly float[] EmbA = FaceMath.L2Normalize(new[] { 1f, 2f, 3f, 4f });
    private static readonly float[] EmbB = FaceMath.L2Normalize(new[] { -3f, 1f, 0.5f, 0f });
    private static readonly float[] EmbA2 = FaceMath.L2Normalize(new[] { 1f, 2f, 3f, 4.5f });

    public CatalogFaceRepositoryTests()
    {
        _albumDir = Path.Combine(Path.GetTempPath(), $"calbum_{Guid.NewGuid():N}");
        _catalogPath = Path.Combine(Path.GetTempPath(), $"cat_test_{Guid.NewGuid():N}.db");
        _album = new SqliteFaceRepository(Path.Combine(_albumDir, "faces.db"));
        _catalog = new PeopleCatalog(_catalogPath);
        _repo = new CatalogFaceRepository(_album, _catalog, _albumDir);
    }

    [Fact]
    public void EnrollWritesCatalogAuthoritativelyAndMirrorsLocally()
    {
        _repo.Enroll("alice", "/shots/x.jpg#face1", EmbA);
        Assert.Contains("alice", _catalog.GetPeople());
        Assert.Contains("alice", _album.GetPeople());
        Assert.Equal(1, _catalog.TemplateCount());
    }

    [Fact]
    public void ConstructionRegistersAlbumInCatalogRegistry()
    {
        Assert.Contains(PhotoKeys.Normalize(_albumDir), _catalog.GetAlbums());
    }

    [Fact]
    public void MatchUsesCatalogEvenWhenLocalTemplatesAreGone()
    {
        _repo.Enroll("alice", "/shots/x.jpg#face1", EmbA);
        // Drop only the LOCAL mirror: identity lives in the catalog.
        using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(_albumDir, "faces.db") }.ToString()))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM templates";
            cmd.ExecuteNonQuery();
        }
        var match = _repo.Match(EmbA2, 0.45);
        Assert.NotNull(match);
        Assert.Equal("alice", match!.Name);
    }

    [Fact]
    public void RematchUnmatchedResolvesCatalogNamesToLocalLinkage()
    {
        _repo.Enroll("alice", "/shots/x.jpg#face1", EmbA);
        var face = new FaceDetection(1, 2, 30, 40, 0.9f, new float[0]);
        _album.ReplacePhotoFaces("/shots/y.jpg", new[] { new MatchedFace(face, EmbA2, null) });

        var affected = _repo.RematchUnmatched(0.45);
        Assert.Equal(new[] { "/shots/y.jpg" }, affected);
        Assert.Equal(new[] { "/shots/y.jpg" }, _album.FindPersonPhotos("alice").Select(p => p.PhotoPath));
        Assert.Empty(_album.GetUnmatchedFaces(10));
    }

    [Fact]
    public void RematchUnmatchedAgainstDryRunReportsWithoutWriting()
    {
        var face = new FaceDetection(1, 2, 30, 40, 0.9f, new float[0]);
        _album.ReplacePhotoFaces("/shots/y.jpg", new[] { new MatchedFace(face, EmbA2, null) });
        var templates = new (string, float[])[] { ("alice", EmbA) };

        // dry-run reports the match but leaves the face unmatched and creates no person
        var preview = _album.RematchUnmatchedAgainst(templates, 0.45, apply: false);
        Assert.Equal(new[] { "/shots/y.jpg" }, preview);
        Assert.Single(_album.GetUnmatchedFaces(10));

        // apply writes the linkage
        var applied = _album.RematchUnmatchedAgainst(templates, 0.45, apply: true);
        Assert.Equal(new[] { "/shots/y.jpg" }, applied);
        Assert.Equal(new[] { "/shots/y.jpg" }, _album.FindPersonPhotos("alice").Select(p => p.PhotoPath));
        Assert.Empty(_album.GetUnmatchedFaces(10));
    }

    [Fact]
    public void SearchFacesAgainstSurfacesHitsEvenWhenUnlinked()
    {
        var face = new FaceDetection(1, 2, 30, 40, 0.9f, new float[0]);
        // both faces are UNMATCHED (no person linkage)
        _album.ReplacePhotoFaces("/shots/a.jpg", new[] { new MatchedFace(face, EmbA, null) });
        _album.ReplacePhotoFaces("/shots/b.jpg", new[] { new MatchedFace(face, EmbB, null) });

        // searching by an identity's template finds the photo by embedding alone
        var results = _album.SearchFacesAgainst(new[] { EmbA }, 0.45);
        Assert.Equal(new[] { "/shots/a.jpg" }, results.Select(r => r.PhotoPath));
        Assert.True(results[0].Similarity > 0.9);
    }

    [Fact]
    public void ReplacePhotoFacesCreatesLinkageRowsForCatalogNames()
    {
        var face = new FaceDetection(1, 2, 30, 40, 0.9f, new float[0]);
        _repo.ReplacePhotoFaces("/shots/z.jpg", new[] { new MatchedFace(face, EmbA, new PersonMatch("carol", 0.9f)) });

        using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(_albumDir, "faces.db") }.ToString()))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM faces f JOIN people p ON p.id = f.person_id WHERE p.name = 'carol'";
            Assert.Equal(1L, cmd.ExecuteScalar());
        }
    }

    public void Dispose()
    {
        _repo.Dispose();
        TryDelete(_catalogPath);
        TryDelete(Path.Combine(_albumDir, "faces.db"));
        Directory.Delete(_albumDir, true);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { }
    }
}

public class AlbumRepathTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteFaceRepository _repo;

    public AlbumRepathTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"repath_test_{Guid.NewGuid():N}.db");
        _repo = new SqliteFaceRepository(_dbPath);
    }

    [Fact]
    public void RepathRewritesFaceAndTemplatePathsOnlyUnderOldRoot()
    {
        var old = "/mnt/photos/trip";
        var moved = "/home/me/photos/trip-2026";
        var face = new FaceDetection(0, 0, 10, 10, 1f, new float[0]);
        _repo.ReplacePhotoFaces(Path.Combine(old, "a.jpg"), new[] { new MatchedFace(face, EmbX(), new PersonMatch("alice", 0.9f)) });
        _repo.ReplacePhotoFaces("/other/b.jpg", new[] { new MatchedFace(face, EmbX(), new PersonMatch("alice", 0.9f)) });
        _repo.Enroll("alice", Path.Combine(old, "a.jpg"), EmbX());

        var updated = _repo.Repath(old, moved);

        Assert.Equal(2, updated); // one faces.photo_path + one templates.source_path
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _dbPath }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM faces WHERE photo_path = $p";
        cmd.Parameters.AddWithValue("$p", Path.Combine(moved, "a.jpg"));
        Assert.Equal(1L, cmd.ExecuteScalar());
        using var cmd2 = c.CreateCommand();
        cmd2.CommandText = "SELECT COUNT(*) FROM faces WHERE photo_path = '/other/b.jpg'";
        Assert.Equal(1L, cmd2.ExecuteScalar());
    }

    private static float[] EmbX() => FaceMath.L2Normalize(new[] { 1f, 0f, 0f, 1f });

    public void Dispose()
    {
        _repo.Dispose();
        File.Delete(_dbPath);
    }
}
