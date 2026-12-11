using PhotoAnalyzer.Implementations;
using PhotoAnalyzer.Models;

public class TagFilterTests
{
    private static ImageAnalysisResult Result(params (string Name, double Confidence)[] tags) =>
        new("/photos/a.jpg", tags.Select(t => new Tag(t.Name, t.Confidence)).ToList());

    [Fact]
    public void DropsTagsBelowFloor_KeepsRestInOrder()
    {
        var filtered = TagFilter.ApplyScoreFloor(
            Result(("dog", 0.55), ("puppy", 0.20), ("diaper", 0.03)), 0.10);

        Assert.Equal(new[] { "dog", "puppy" }, filtered.Tags.Select(t => t.Name));
    }

    [Fact]
    public void KeepsTopTag_WhenNothingPassesFloor()
    {
        var filtered = TagFilter.ApplyScoreFloor(
            Result(("stretcher", 0.12), ("hospital", 0.05)), 0.20);

        Assert.Equal(new[] { "stretcher" }, filtered.Tags.Select(t => t.Name));
    }

    [Fact]
    public void ZeroFloor_KeepsEverything()
    {
        var original = Result(("dog", 0.55), ("diaper", 0.03));
        Assert.Same(original, TagFilter.ApplyScoreFloor(original, 0));
    }

    [Fact]
    public void FloorAtOne_KeepsTopTagOnly()
    {
        var filtered = TagFilter.ApplyScoreFloor(Result(("dog", 0.55)), 1.0);
        Assert.Single(filtered.Tags);
    }
}
