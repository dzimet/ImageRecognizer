using PhotoAnalyzer;
using PhotoAnalyzer.Implementations;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

public class SharpnessTests
{
    private static Image<Rgb24> Checkerboard(int cell = 32, int w = 512, int h = 512)
    {
        var img = new Image<Rgb24>(w, h);
        img.ProcessPixelRows(acc =>
        {
            for (var y = 0; y < acc.Height; y++)
            {
                var row = acc.GetRowSpan(y);
                for (var x = 0; x < row.Length; x++)
                {
                    var on = (x / cell + y / cell) % 2 == 0;
                    row[x] = on ? new Rgb24(250, 250, 250) : new Rgb24(5, 5, 5);
                }
            }
        });
        return img;
    }

    [Fact]
    public void SharpImageScoresFarAboveBlurredVersion()
    {
        using var sharp = Checkerboard();
        using var blurred = sharp.Clone(x => x.GaussianBlur(6));

        var sharpScore = Sharpness.LaplacianVariance(sharp);
        var blurredScore = Sharpness.LaplacianVariance(blurred);

        Assert.True(sharpScore > 10 * blurredScore, $"sharp {sharpScore} vs blurred {blurredScore}");
    }

    [Fact]
    public void FlatImageScoresNearZero()
    {
        using var flat = new Image<Rgb24>(128, 128, new Rgb24(128, 128, 128));

        Assert.True(Sharpness.LaplacianVariance(flat) < 1.0);
    }

    [Fact]
    public void AuditRequiresBlurFlag()
    {
        Assert.NotNull(CommandLineOptions.Parse(new[] { "audit", "--album", "/a" }).Error);
    }

    [Fact]
    public void AuditParsesThresholdAndJson()
    {
        var r = CommandLineOptions.Parse(new[] { "audit", "--album", "/a", "--blur", "--threshold", "42.5", "--json" });

        Assert.Null(r.Error);
        Assert.Equal("audit", r.Verb);
        Assert.True(r.BlurAudit);
        Assert.Equal(42.5, r.BlurThreshold);
    }

    [Fact]
    public void BlurOutsideAuditIsUsageError()
    {
        Assert.NotNull(CommandLineOptions.Parse(new[] { "dedup", "--album", "/a", "--blur" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "analyze", "/a", "--threshold", "5" }).Error);
    }
}
