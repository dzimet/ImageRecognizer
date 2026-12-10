using PhotoAnalyzer.Implementations;
using PhotoAnalyzer.Models;

public class ScrfdFaceDetectorTests
{
    private static FaceDetection Face(float x, float y, float size, float score) =>
        new(x, y, size, size, score, new float[10]);

    [Fact]
    public void IoU_Identical_IsOne()
    {
        Assert.Equal(1.0, ScrfdFaceDetector.IoU(Face(0, 0, 10, 1), Face(0, 0, 10, 1)), 5);
    }

    [Fact]
    public void IoU_Disjoint_IsZero()
    {
        Assert.Equal(0.0, ScrfdFaceDetector.IoU(Face(0, 0, 10, 1), Face(20, 20, 10, 1)), 5);
    }

    [Fact]
    public void IoU_HalfOverlap_IsOneThird()
    {
        Assert.Equal(1.0 / 3.0, ScrfdFaceDetector.IoU(Face(0, 0, 10, 1), Face(5, 0, 10, 1)), 5);
    }

    [Fact]
    public void GreedyNms_SuppressesDuplicateKeepingBestScore()
    {
        var faces = new List<FaceDetection> { Face(1, 1, 10, 0.6f), Face(0, 0, 10, 0.9f), Face(50, 50, 10, 0.8f) };
        var kept = ScrfdFaceDetector.GreedyNms(faces, 0.4f);
        Assert.Equal(2, kept.Count);
        Assert.Equal(0.9f, kept[0].Score);
        Assert.Equal(0.8f, kept[1].Score);
    }

    [Fact]
    public void GreedyNms_KeepsDistinctBoxes()
    {
        var faces = new List<FaceDetection> { Face(0, 0, 10, 0.9f), Face(20, 20, 10, 0.7f) };
        Assert.Equal(2, ScrfdFaceDetector.GreedyNms(faces, 0.4f).Count);
    }

    [Fact]
    public void GreedyNms_EmptyInput_ReturnsEmpty()
    {
        Assert.Empty(ScrfdFaceDetector.GreedyNms(new List<FaceDetection>(), 0.4f));
    }
}
