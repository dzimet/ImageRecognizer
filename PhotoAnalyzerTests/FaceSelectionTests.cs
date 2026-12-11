using PhotoAnalyzer.Implementations;
using PhotoAnalyzer.Models;

public class FaceSelectionTests
{
    private static FaceWithEmbedding Face(float score) =>
        new(new FaceDetection(0, 0, 10, 10, score, new float[10]), new float[4]);

    [Fact]
    public void SingleFace_DefaultsToFirst()
    {
        Assert.Equal(0, FaceSelection.ResolveIndex(1, null));
        Assert.Equal(0, FaceSelection.ResolveIndex(1, 1));
    }

    [Fact]
    public void MultipleFaces_WithoutIndex_IsAnError()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => FaceSelection.ResolveIndex(4, null));
        Assert.Contains("--face", ex.Message);
    }

    [Fact]
    public void Index_IsOneBased()
    {
        Assert.Equal(1, FaceSelection.ResolveIndex(4, 2));
        Assert.Equal(3, FaceSelection.ResolveIndex(4, 4));
    }

    [Fact]
    public void OutOfRange_IsAnError()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => FaceSelection.ResolveIndex(2, 5));
        Assert.Contains("out of range", ex.Message);
    }

    [Fact]
    public void NoFaces_IsAnError()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => FaceSelection.ResolveIndex(0, null));
        Assert.Contains("no faces detected", ex.Message);
    }

    [Fact]
    public void DescribeFaces_ListsEveryFaceWithBox()
    {
        var description = FaceSelection.DescribeFaces(new[] { Face(0.9f), Face(0.7f) });

        Assert.Contains("face 1:", description);
        Assert.Contains("face 2:", description);
        Assert.Contains("box=(0,0,10x10)", description);
    }
}
