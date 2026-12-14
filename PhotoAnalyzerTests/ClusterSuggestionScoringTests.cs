using System;
using System.Collections.Generic;
using System.Linq;
using PhotoAnalyzer.Implementations;
using PhotoAnalyzer.Interfaces;
using Xunit;

public class ClusterSuggestionScoringTests
{
    private static float[] V(double x, double y) => new[] { (float)x, (float)y };

    private static IReadOnlyList<DateTime?> NoTimes(IReadOnlyList<string> _) =>
        new DateTime?[0];

    private static IReadOnlyList<DateTime> NoPersonTimes(string _) => new DateTime[0];

    // The whole cluster is scored, not just its first face: an identity that only
    // matches a later member must still rank first (the old Faces[0]-only logic
    // would have missed it entirely).
    [Fact]
    public void Rank_UsesBestFaceInCluster_NotJustFirst()
    {
        var faces = new List<(string, float[])> { ("p1", V(0, 1)), ("p2", V(1, 0)) };
        var templates = new List<(string, float[])> { ("alice", V(1, 0)), ("bob", V(0.707, 0.707)) };

        var ranked = ClusterSuggestionScoring.Rank(faces, templates, NoTimes, NoPersonTimes, 3);

        Assert.Equal("alice", ranked[0].Name);
        Assert.Equal(1.0, ranked[0].Similarity, 4);
    }

    [Fact]
    public void Rank_FallsBackToSimilarityOrder_WhenNoTimestamps()
    {
        var faces = new List<(string, float[])> { ("p1", V(1, 0)) };
        var templates = new List<(string, float[])>
        {
            ("alice", V(1, 0)), ("bob", V(0.8, 0.6)), ("carol", V(0, 1)),
        };

        var ranked = ClusterSuggestionScoring.Rank(faces, templates, NoTimes, NoPersonTimes, 3);

        Assert.Equal(new[] { "alice", "bob", "carol" }, ranked.Select(r => r.Name));
        foreach (var s in ranked)
            Assert.Equal(s.Similarity, s.Confidence, 5); // no temporal support => confidence == similarity
    }

    // A temporally-close candidate nudges past a slightly-higher-similarity stranger,
    // but the gap is what a nudge should overturn (not a large similarity gap).
    [Fact]
    public void Rank_TemporalLocality_BreaksNearTieTowardRecency()
    {
        var shoot = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);
        var faces = new List<(string, float[])> { ("p1", V(1, 0)) };
        var templates = new List<(string, float[])>
        {
            ("alice", V(0.70, 0.714)), // cos ~0.70, photographed the next day
            ("bob", V(0.72, 0.694)),   // cos ~0.72, last seen a year ago
        };

        var ranked = ClusterSuggestionScoring.Rank(
            faces, templates,
            _ => new DateTime?[] { shoot },
            name => name == "alice"
                ? new[] { shoot.AddDays(1) }
                : new[] { shoot.AddDays(-365) },
            2);

        Assert.Equal("alice", ranked[0].Name);
        Assert.True(ranked[0].TemporalScore > 0.9);
    }

    [Fact]
    public void Rank_SmallSimilarityGap_IsNotOverturnedByTemporal()
    {
        var shoot = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);
        var faces = new List<(string, float[])> { ("p1", V(1, 0)) };
        var templates = new List<(string, float[])>
        {
            ("strong", V(1, 0)),        // cos 1.0, no temporal support
            ("distant", V(0.707, 0.707)), // cos 0.707, photographed same day
        };

        var ranked = ClusterSuggestionScoring.Rank(
            faces, templates,
            _ => new DateTime?[] { shoot },
            name => name == "distant" ? new[] { shoot } : new DateTime[0],
            2);

        Assert.Equal("strong", ranked[0].Name);
    }

    [Fact]
    public void Rank_EmptyInputs_ReturnEmpty()
    {
        Assert.Empty(ClusterSuggestionScoring.Rank(
            new List<(string, float[])>(), new List<(string, float[])> { ("alice", V(1, 0)) }, NoTimes, NoPersonTimes, 3));
        Assert.Empty(ClusterSuggestionScoring.Rank(
            new List<(string, float[])> { ("p1", V(1, 0)) }, new List<(string, float[])>(), NoTimes, NoPersonTimes, 3));
    }

    [Fact]
    public void Rank_RespectsTopN()
    {
        var faces = new List<(string, float[])> { ("p1", V(1, 0)) };
        var templates = new List<(string, float[])>
        {
            ("a", V(1, 0)), ("b", V(0.9, 0.4)), ("c", V(0.8, 0.6)),
        };

        var ranked = ClusterSuggestionScoring.Rank(faces, templates, NoTimes, NoPersonTimes, 2);

        Assert.Equal(2, ranked.Count);
    }

    [Fact]
    public void TemporalScore_IsOneForSameTime_ZeroWithoutOverlap()
    {
        var t = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(1.0, ClusterSuggestionScoring.TemporalScore(new[] { t }, new[] { t }), 6);
        Assert.Equal(0.0, ClusterSuggestionScoring.TemporalScore(new DateTime[0], new[] { t }), 6);
        Assert.Equal(0.0, ClusterSuggestionScoring.TemporalScore(new[] { t }, new DateTime[0]), 6);
        Assert.True(ClusterSuggestionScoring.TemporalScore(new[] { t }, new[] { t.AddDays(60) }) < 0.1);
    }

    [Fact]
    public void Confidence_BlendsTowardOneWithoutExceedingIt()
    {
        Assert.Equal(0.5, ClusterSuggestionScoring.Confidence(0.5, 0.0), 6);
        Assert.Equal(1.0, ClusterSuggestionScoring.Confidence(1.0, 1.0), 6);
        Assert.Equal(0.56, ClusterSuggestionScoring.Confidence(0.5, 1.0), 6); // 0.5 + 0.12*1*0.5
        Assert.Equal(0.12, ClusterSuggestionScoring.Confidence(-0.5, 1.0), 6); // negative similarity clamps to 0
        Assert.InRange(ClusterSuggestionScoring.Confidence(0.9, 1.0), 0.9, 1.0);
    }
}
