using PhotoAnalyzer.Implementations;

public class FaceMathTests
{
    [Fact]
    public void CosineSimilarity_Identical_IsOne()
    {
        var a = new[] { 0.1f, -0.4f, 0.7f, 0.3f };
        Assert.Equal(1.0, FaceMath.CosineSimilarity(a, a), 5);
    }

    [Fact]
    public void CosineSimilarity_Scaled_IsStillOne()
    {
        var a = new[] { 1f, 2f, 3f };
        var b = new[] { 5f, 10f, 15f };
        Assert.Equal(1.0, FaceMath.CosineSimilarity(a, b), 5);
    }

    [Fact]
    public void CosineSimilarity_Orthogonal_IsZero()
    {
        Assert.Equal(0.0, FaceMath.CosineSimilarity(new[] { 1f, 0f }, new[] { 0f, 1f }), 5);
    }

    [Fact]
    public void CosineSimilarity_Opposite_IsMinusOne()
    {
        Assert.Equal(-1.0, FaceMath.CosineSimilarity(new[] { 1f, 2f }, new[] { -1f, -2f }), 5);
    }

    [Fact]
    public void CosineSimilarity_ZeroVector_IsZero()
    {
        Assert.Equal(0.0, FaceMath.CosineSimilarity(new[] { 0f, 0f }, new[] { 1f, 2f }), 5);
    }

    [Fact]
    public void CosineSimilarity_LengthMismatch_Throws()
    {
        Assert.Throws<ArgumentException>(() => FaceMath.CosineSimilarity(new[] { 1f }, new[] { 1f, 2f }));
    }

    [Fact]
    public void L2Normalize_ProducesUnitLength()
    {
        var v = FaceMath.L2Normalize(new[] { 3f, 4f });
        Assert.Equal(0.6f, v[0], 5);
        Assert.Equal(0.8f, v[1], 5);
    }

    [Fact]
    public void L2Normalize_ZeroVector_StaysZero()
    {
        var v = FaceMath.L2Normalize(new[] { 0f, 0f });
        Assert.Equal(0f, v[0]);
        Assert.Equal(0f, v[1]);
    }
}
