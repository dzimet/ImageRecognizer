using PhotoAnalyzer.Implementations;
using PhotoAnalyzer.Models;

public class FaceAlignmentTests
{
    [Fact]
    public void EstimateSimilarityTransform_TemplateToTemplate_IsIdentity()
    {
        var m = FaceAlignment.EstimateSimilarityTransform(FaceAlignment.TemplatePoints, FaceAlignment.TemplatePoints);
        Assert.Equal(1.0, m.A, 3);
        Assert.Equal(0.0, m.B, 3);
        Assert.Equal(0.0, m.C, 3);
        Assert.Equal(1.0, m.D, 3);
        Assert.Equal(0.0, m.Tx, 3);
        Assert.Equal(0.0, m.Ty, 3);
    }

    [Fact]
    public void EstimateSimilarityTransform_RotatedScaledPoints_MapsBackOntoTemplate()
    {
        var dst = FaceAlignment.TemplatePoints;
        double angle = 0.6, scale = 1.7, tx = 300.0, ty = -120.0;
        var cos = Math.Cos(angle) * scale;
        var sin = Math.Sin(angle) * scale;

        var src = new float[10];
        for (var i = 0; i < 5; i++)
        {
            var x = dst[i * 2];
            var y = dst[i * 2 + 1];
            src[i * 2] = (float)(cos * x - sin * y + tx);
            src[i * 2 + 1] = (float)(sin * x + cos * y + ty);
        }

        var m = FaceAlignment.EstimateSimilarityTransform(src, dst);
        for (var i = 0; i < 5; i++)
        {
            var (ax, ay) = m.Apply(src[i * 2], src[i * 2 + 1]);
            Assert.Equal(dst[i * 2], ax, 1);
            Assert.Equal(dst[i * 2 + 1], ay, 1);
        }
    }

    [Fact]
    public void Invert_RoundTrips()
    {
        var m = new AffineTransform(1.3, -0.4, 10, 0.4, 1.3, -5);
        var inv = m.Invert();
        var (x, y) = m.Apply(7.5, -3.25);
        var (rx, ry) = inv.Apply(x, y);
        Assert.Equal(7.5, rx, 5);
        Assert.Equal(-3.25, ry, 5);
    }

    [Fact]
    public void EstimateAlignment_TemplateLandmarks_YieldNearIdentity()
    {
        var m = FaceAlignment.EstimateAlignment(FaceAlignment.TemplatePoints);
        Assert.Equal(1.0, m.A, 3);
        Assert.Equal(1.0, m.D, 3);
        Assert.Equal(0.0, m.Tx, 3);
        Assert.Equal(0.0, m.Ty, 3);
    }

    [Fact]
    public void WarpAffine_TranslationMovesPixelToExpectedLocation()
    {
        var pixels = new byte[112 * 112 * 3];
        pixels[0] = 1; pixels[1] = 2; pixels[2] = 3;
        var source = new RgbImage(112, 112, pixels);

        var forward = new AffineTransform(1, 0, 10, 0, 1, 0);
        var warped = FaceAlignment.WarpAffine(source, forward, 112, 112);

        var redIndex = 10 * 3;
        Assert.Equal(1, warped.Rgb.Span[redIndex]);
        Assert.Equal(2, warped.Rgb.Span[redIndex + 1]);
        Assert.Equal(3, warped.Rgb.Span[redIndex + 2]);
        Assert.Equal(0, warped.Rgb.Span[0]);
    }
}
