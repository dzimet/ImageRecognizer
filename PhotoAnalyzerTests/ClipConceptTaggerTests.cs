using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PhotoAnalyzer;
using PhotoAnalyzer.Implementations;
using PhotoAnalyzer.Interfaces;

public class ClipConceptTaggerTests
{
    private sealed class StubTextEmbedder : IClipTextEmbedder
    {
        public Task<float[]> EmbedTextAsync(string text)
        {
            var vec = new float[32];
            var dimension = StableDim(text);
            vec[dimension] = 1f;
            return Task.FromResult(vec);
        }

        // Deterministic across processes (unlike string.GetHashCode, which is
        // seed-randomized per run and caused concept-vector collisions).
        private static int StableDim(string text)
        {
            uint h = 2166136261;
            foreach (var b in System.Text.Encoding.UTF8.GetBytes(text))
                h = (h ^ b) * 16777619;
            return (int)(h % 32);
        }

        public void Dispose() { }
    }

    private static async Task<(ClipConceptTagger Tagger, Dictionary<string, float[]> Vectors)> BuildTagger(params string[] concepts)
    {
        var embedder = new StubTextEmbedder();
        var tagger = new ClipConceptTagger(embedder);
        await tagger.PrepareAsync(null, concepts);
        var vectors = new Dictionary<string, float[]>();
        foreach (var concept in concepts)
            vectors[concept] = embedder.EmbedTextAsync(ClipConceptTagger.PromptTemplates[0]
                .Replace("{0}", concept)).Result;
        return (tagger, vectors);
    }

    [Fact]
    public async Task ClassifiesImageTowardItsMatchingConcept()
    {
        var (tagger, vectors) = await BuildTagger("cat", "dog", "mountain");

        var tags = tagger.Classify(vectors["cat"], topK: 2, threshold: 0.5);

        Assert.Contains("cat", tags.Select(t => t.Name));
        Assert.DoesNotContain("dog", tags.Select(t => t.Name));
    }

    [Fact]
    public async Task BelowThresholdProducesNoTags()
    {
        var (tagger, vectors) = await BuildTagger("cat", "dog");

        var tags = tagger.Classify(vectors["cat"], topK: 5, threshold: 1.5);

        Assert.Empty(tags);
    }

    [Fact]
    public async Task TopKLimitsTagCount()
    {
        var (tagger, vectors) = await BuildTagger("cat");

        var tags = tagger.Classify(vectors["cat"], topK: 0, threshold: 0.5);

        Assert.Empty(tags);
    }

    [Fact]
    public void VocabularyLoadsFromAssets()
    {
        var vocab = ClipConceptTagger.LoadVocabulary();

        Assert.True(vocab.Count >= 4000, $"expected ~4k concepts, got {vocab.Count}");
        Assert.Equal(vocab.Count, vocab.Distinct(StringComparer.Ordinal).Count());
        Assert.Contains("animal", vocab);
    }

    private sealed class DictionaryEmbedder : IClipTextEmbedder
    {
        private static readonly Dictionary<string, float[]> Map = new()
        {
            ["tent"] = new float[] { 1, 0, 0 },
            ["banana"] = new float[] { 0, 1, 0 },
            ["coral"] = new float[] { 0, 0, 1 },
        };

        public Task<float[]> EmbedTextAsync(string text) =>
            Task.FromResult(Map.FirstOrDefault(kv => text.Contains(kv.Key, StringComparison.OrdinalIgnoreCase)).Value
                            ?? new float[] { 0, 0, 0 });

        public void Dispose() { }
    }

    [Fact]
    public async Task NearestConceptsRanksByCosineSimilarity()
    {
        var tagger = new ClipConceptTagger(new DictionaryEmbedder());
        await tagger.PrepareAsync(null, new[] { "tent", "banana", "coral" });
        var query = new float[] { 1, 0, 0 };
        var near = tagger.NearestConcepts(query, 3, 0.5);
        Assert.Equal(new[] { "tent" }, near);
    }

    [Fact]
    public async Task TryPrepareCachedAsyncFailsWithoutCache()
    {
        var tagger = new ClipConceptTagger(new StubTextEmbedder());
        Assert.False(await tagger.TryPrepareCachedAsync());
    }

    [Fact]
    public async Task EncodeConceptMaxFallsBackToRawWithoutTaggerOrMatches()
    {
        var vectors = await QueryEncoder.EncodeConceptMaxAsync(new StubTextEmbedder(), null, "whatever");
        Assert.Single(vectors);

        var (tagger, _) = await BuildTagger("tent", "banana", "coral");
        var noMatch = await QueryEncoder.EncodeConceptMaxAsync(new StubTextEmbedder(), tagger, "zqxjv wplkt mnbzz");
        Assert.Single(noMatch);
    }

    [Fact]
    public void VocabularyAssetIsAvailableFromRepo()
    {
        Assert.True(ClipConceptTagger.IsVocabularyAvailable());
    }

    [Theory]
    [InlineData(0.0, 0.11)]
    [InlineData(0.30, 0.26)]
    [InlineData(1.0, 0.61)]
    public void MinScoreMapsToCosineFloor(double minScore, double expectedFloor)
    {
        Assert.Equal(expectedFloor, ClipConceptTagger.FloorForMinScore(minScore), 3);
    }

    [Theory]
    [InlineData(0.26, 0.30)]
    [InlineData(0.36, 0.50)]
    [InlineData(0.05, 0.0)]
    [InlineData(0.9, 1.0)]
    public void CosineMapsToDisplayConfidence(double cosine, double expected)
    {
        Assert.Equal(expected, ClipConceptTagger.DisplayConfidence(cosine), 3);
    }

    [Fact]
    public void FloatByteRoundtripPreservesValues()
    {
        var original = new float[] { 1.5f, -2.25f, 0f, 3.75e-4f };

        var restored = FaceMath.FloatsFromBytes(FaceMath.BytesFromFloats(original));

        Assert.Equal(original, restored);
    }

    [Fact]
    public void ConceptsFlagOnlyAppliesToEval()
    {
        Assert.NotNull(CommandLineOptions.Parse(new[] { "analyze", "/a", "--concepts" }).Error);
        Assert.Null(CommandLineOptions.Parse(new[] { "eval", "--album", "/a", "--concepts" }).Error);
    }

    [Fact]
    public void VocabularyEnvOverrideSelectsCustomFile()
    {
        var path = Path.Combine(Path.GetTempPath(), "concepts-test-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(path, "alpha\nbeta\n# comment\ngamma\n");
        var previous = Environment.GetEnvironmentVariable(ClipConceptTagger.VocabularyEnvVar);
        try
        {
            Environment.SetEnvironmentVariable(ClipConceptTagger.VocabularyEnvVar, path);
            Assert.True(ClipConceptTagger.IsVocabularyAvailable());
            Assert.Equal(new[] { "alpha", "beta", "gamma" }, ClipConceptTagger.LoadVocabulary());
        }
        finally
        {
            Environment.SetEnvironmentVariable(ClipConceptTagger.VocabularyEnvVar, previous);
            File.Delete(path);
        }
    }

    [Fact]
    public void VocabularyEnvOverrideMissingPathYieldsNoVocabulary()
    {
        var previous = Environment.GetEnvironmentVariable(ClipConceptTagger.VocabularyEnvVar);
        try
        {
            Environment.SetEnvironmentVariable(
                ClipConceptTagger.VocabularyEnvVar,
                Path.Combine(Path.GetTempPath(), "no-such-concepts-" + Guid.NewGuid().ToString("N") + ".txt"));
            Assert.False(ClipConceptTagger.IsVocabularyAvailable());
            Assert.Empty(ClipConceptTagger.LoadVocabulary());
        }
        finally
        {
            Environment.SetEnvironmentVariable(ClipConceptTagger.VocabularyEnvVar, previous);
        }
    }
}
