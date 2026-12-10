using PhotoAnalyzer.Implementations;
using PhotoAnalyzer.Models;

public class FacePipelineTests : IDisposable
{
    private readonly ScrfdFaceDetector _detector;
    private readonly ArcFaceEmbedder _embedder;
    private readonly OnnxFaceAnalyzer _analyzer;

    public FacePipelineTests()
    {
        var det = FindRepoAsset(Path.Combine("models", "det_10g.onnx"));
        var arc = FindRepoAsset(Path.Combine("models", "w600k_r50.onnx"));
        if (det == null || arc == null)
        {
            _detector = null!;
            _embedder = null!;
            _analyzer = null!;
            return;
        }
        _detector = new ScrfdFaceDetector(det);
        _embedder = new ArcFaceEmbedder(arc);
        _analyzer = new OnnxFaceAnalyzer(new ImageSharpDecoder(), _detector, _embedder);
    }

    public void Dispose()
    {
        _detector?.Dispose();
        _embedder?.Dispose();
    }

    // Models are fetched by scripts/get-model.sh and test images by scripts/get-testdata.sh;
    // when absent the integration checks are no-ops.
    private static bool Skip() =>
        FindRepoAsset(Path.Combine("models", "det_10g.onnx")) == null ||
        FindRepoAsset(Path.Combine("testdata", "faces", "linus_a.jpg")) == null;

    private static string? FindRepoAsset(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var depth = 0; depth < 8 && dir != null; depth++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private async Task<IReadOnlyList<FaceWithEmbedding>> Detect(string asset)
    {
        var path = FindRepoAsset(Path.Combine("testdata", "faces", asset))!;
        return await _analyzer.DetectAndEmbedAsync(path);
    }

    [Fact]
    public async Task SinglePortraitYieldsOneNormalizedEmbedding()
    {
        if (Skip()) return;
        var faces = await Detect("linus_a.jpg");
        var face = Assert.Single(faces);
        Assert.Equal(512, face.Embedding.Length);
        Assert.Equal(1.0, Math.Sqrt(face.Embedding.Sum(v => (double)v * v)), 2);
        Assert.InRange(face.Face.Width, 80, 250);
        Assert.InRange(face.Face.Height, 120, 320);
    }

    [Fact]
    public async Task SamePersonDifferentPhotos_MatchesAboveThreshold()
    {
        if (Skip()) return;
        var a = await Detect("linus_a.jpg");
        var b = await Detect("linus_b.jpg");
        var crowd = await Detect("linus_crowd.jpg");

        Assert.InRange(FaceMath.CosineSimilarity(a[0].Embedding, b[0].Embedding), 0.5, 1.0);
        Assert.InRange(FaceMath.CosineSimilarity(a[0].Embedding, crowd[0].Embedding), 0.6, 1.0);
    }

    [Fact]
    public async Task DifferentPerson_StaysBelowThreshold()
    {
        if (Skip()) return;
        var a = await Detect("linus_a.jpg");
        var hopper = await Detect("hopper.jpg");
        Assert.NotEmpty(hopper);
        Assert.True(FaceMath.CosineSimilarity(a[0].Embedding, hopper[0].Embedding) < 0.25);
    }

    [Fact]
    public async Task CrowdPhotoDetectsMultipleFacesAndLinusIsBest()
    {
        if (Skip()) return;
        var crowd = await Detect("linus_crowd.jpg");
        Assert.True(crowd.Count >= 3, $"expected the 4 faces of the 2002 conference photo, got {crowd.Count}");
        Assert.All(crowd, f => Assert.True(f.Face.Width * f.Face.Height > 100));

        var a = await Detect("linus_a.jpg");
        var sims = crowd.Select(f => FaceMath.CosineSimilarity(a[0].Embedding, f.Embedding)).ToList();
        Assert.True(sims[0] > 0.6);
        Assert.True(sims.Max() == sims[0], "Linus should be the highest-scoring face in the crowd");
        Assert.All(sims.Skip(1), s => Assert.True(s < 0.25));
    }
}
