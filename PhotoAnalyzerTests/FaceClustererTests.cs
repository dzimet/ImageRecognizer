using PhotoAnalyzer.Implementations;

public class FaceClustererTests
{
    private static (long Id, float[] Embedding) Face(long id, float[] v) => (id, FaceMath.L2Normalize(v));

    [Fact]
    public void DissimilarFaces_EachBecomesOwnCluster_NamedByLowestId()
    {
        var faces = new[]
        {
            Face(10, new[] { 1f, 0f }),
            Face(20, new[] { 0f, 1f }),
        };

        var result = FaceClusterer.Cluster(faces, 0.45);

        Assert.Equal(10L, result[10]);
        Assert.Equal(20L, result[20]);
    }

    [Fact]
    public void SimilarFaces_JoinFirstCluster()
    {
        var faces = new[]
        {
            Face(5, new[] { 1f, 0f }),
            Face(6, new[] { 0.99f, 0.01f }),
        };

        var result = FaceClusterer.Cluster(faces, 0.45);

        Assert.Equal(5L, result[5]);
        Assert.Equal(5L, result[6]);
    }

    [Fact]
    public void TransitiveChain_JoinsThroughMiddleFace()
    {
        var faces = new[]
        {
            Face(1, new[] { 1f, 0f }),
            Face(2, new[] { 0.9f, 0.4f }),
            Face(3, new[] { 0.5f, 0.9f }),
        };

        var result = FaceClusterer.Cluster(faces, 0.6);

        Assert.Equal(1L, result[2]);
        Assert.Equal(1L, result[3]);
    }

    [Fact]
    public void Deterministic_AcrossRunsWithSameInput()
    {
        var faces = new[]
        {
            Face(7, new[] { 1f, 0.1f }),
            Face(8, new[] { 0f, 1f }),
            Face(9, new[] { 0.95f, 0.2f }),
        };

        var a = FaceClusterer.Cluster(faces, 0.5);
        var b = FaceClusterer.Cluster(faces, 0.5);

        Assert.Equal(a.Count, b.Count);
        foreach (var key in a.Keys) Assert.Equal(a[key], b[key]);
    }
}
