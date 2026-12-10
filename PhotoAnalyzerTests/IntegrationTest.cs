using PhotoAnalyzer.Implementations;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

public class IntegrationTest
{
    [Fact]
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
