using PhotoAnalyzer.Implementations;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

public class IntegrationTest
{
    [Fact]
    [Trait("Category", "ModelAssets")]
    public void AnalyzerRuns()
    {
        var model = FindAsset("mobilenetv2-7.onnx");
        if (model == null) return; // models not downloaded (scripts/get-model.sh); nothing to verify

        using var image = new Image<Rgb24>(32, 32, new Rgb24(120, 160, 90));
        var path = Path.Combine(Path.GetTempPath(), $"analyzer_test_{Guid.NewGuid():N}.png");
        try
        {
            image.SaveAsPng(path);

            using var analyzer = new LocalOnnxImageAnalyzer(new ImageSharpDecoder(), model, FindAsset("imagenet_classes.txt")!);
            var result = analyzer.AnalyzeAsync(path).GetAwaiter().GetResult();

            Assert.Equal(path, result.FilePath);
            Assert.Equal(5, result.Tags.Count);
            Assert.All(result.Tags, t => Assert.False(string.IsNullOrWhiteSpace(t.Name)));
            Assert.All(result.Tags, t => Assert.InRange(t.Confidence, 0f, 1f));
            Assert.True(result.Tags[0].Confidence >= result.Tags[^1].Confidence);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    [Trait("Category", "ModelAssets")]
    public void ClipEmbedderRuns()
    {
        var model = FindAsset("clip-vit-base-patch16-vision.onnx");
        if (model == null) return; // model not downloaded (scripts/get-model.sh); nothing to verify

        using var image = new Image<Rgb24>(100, 140, new Rgb24(90, 130, 200));
        var path = Path.Combine(Path.GetTempPath(), $"clip_embed_test_{Guid.NewGuid():N}.png");
        try
        {
            image.SaveAsPng(path);

            using var embedder = new ClipImageEmbedder(new ImageSharpDecoder(), model);
            var embedding = embedder.EmbedAsync(path).GetAwaiter().GetResult();

            Assert.Equal(512, embedding.Length);
            var norm = MathF.Sqrt(embedding.Sum(v => v * v));
            Assert.Equal(1f, norm, 4); // L2-normalized

            // The same solid image must embed consistently.
            var again = embedder.EmbedAsync(path).GetAwaiter().GetResult();
            Assert.True(FaceMath.CosineSimilarity(embedding, again) > 0.999);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    [Trait("Category", "ModelAssets")]
    public void ClipTextEmbedderRuns()
    {
        var model = FindAsset("clip-vit-base-patch16-text.onnx");
        if (model == null) return; // text model not downloaded (scripts/get-model.sh); nothing to verify

        using var embedder = new ClipTextEmbedder(model);

        var a = embedder.EmbedTextAsync("a photo of a cat").GetAwaiter().GetResult();
        Assert.Equal(512, a.Length);
        Assert.Equal(1f, MathF.Sqrt(a.Sum(v => v * v)), 4); // L2-normalized

        // Same query is deterministic; a different query lands elsewhere.
        var same = embedder.EmbedTextAsync("a photo of a cat").GetAwaiter().GetResult();
        var other = embedder.EmbedTextAsync("volleyball game on the beach").GetAwaiter().GetResult();
        Assert.True(FaceMath.CosineSimilarity(a, same) > 0.999);
        Assert.True(FaceMath.CosineSimilarity(a, other) < 0.999);

        // Text vectors are comparable with image vectors (shared space).
        using var imageEmbedder = new ClipImageEmbedder(new ImageSharpDecoder());
        var imgPath = Path.Combine(Path.GetTempPath(), $"clip_xmodal_{Guid.NewGuid():N}.png");
        try
        {
            using var image = new Image<Rgb24>(64, 64, new Rgb24(200, 40, 40));
            image.SaveAsPng(imgPath);
            var img = imageEmbedder.EmbedAsync(imgPath).GetAwaiter().GetResult();
            var cos = FaceMath.CosineSimilarity(a, img);
            Assert.InRange(cos, -1.0001, 1.0001);
            Assert.False(double.IsNaN(cos));
        }
        finally
        {
            File.Delete(imgPath);
        }
    }

    private static string? FindAsset(string fileName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var depth = 0; depth < 8 && dir != null; depth++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "models", fileName);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
