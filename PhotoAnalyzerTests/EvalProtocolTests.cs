using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PhotoAnalyzer.Eval;
using Xunit;

namespace PhotoAnalyzerTests
{
    public class EvalProtocolTests : IDisposable
    {
        private readonly string _dir = Directory.CreateTempSubdirectory("evalproto").FullName;

        [Fact]
        public void LoadQueriesParsesJsonlAndRejectsEmptyExpected()
        {
            var path = Path.Combine(_dir, "queries.jsonl");
            File.WriteAllText(path, """
                {"id":"A1","family":"keyword","query":"dragonfly","expected":["a.jpg","b.jpg"]}

                {"id":"A2","family":"title","query":"sunrise","expected":["c.jpg"]}
                """);

            var queries = EvalProtocol.LoadQueries(path);

            Assert.Equal(2, queries.Count);
            Assert.Equal(("A1", "keyword", "dragonfly"), (queries[0].Id, queries[0].Family, queries[0].Query));
            Assert.Equal(new[] { "a.jpg", "b.jpg" }, queries[0].ExpectedFiles);

            File.WriteAllText(path, """{"id":"B1","family":"keyword","query":"x","expected":[]}""");
            Assert.Throws<InvalidDataException>(() => EvalProtocol.LoadQueries(path));
        }

        [Fact]
        public void NormalizeTagLowercasesAndCollapsesPunctuation() =>
            Assert.Equal("golden retriever", EvalProtocol.NormalizeTag("Golden_Retriever!!  "));

        [Fact]
        public void TagsMatchUsesWholeWordContainment()
        {
            var noAliases = new (string, string)[0];
            Assert.True(EvalProtocol.TagsMatch("golden retriever", "retriever", noAliases));
            Assert.True(EvalProtocol.TagsMatch("retriever", "golden retriever", noAliases));
            Assert.True(EvalProtocol.TagsMatch("golden retriever puppy", "puppy dog", new[] { ("puppy", "dog") }));
            Assert.False(EvalProtocol.TagsMatch("cartoon", "car", noAliases));
            Assert.False(EvalProtocol.TagsMatch("scorpion", "orpion", noAliases));
        }

        [Fact]
        public void AliasMapEnablesVocabularyBridges()
        {
            var aliases = new[] { ("samoyed", "dog") };
            Assert.True(EvalProtocol.TagsMatch("Samoyed", "puppy dog", aliases));
            Assert.False(EvalProtocol.TagsMatch("Samoyed", "puppy dog", new (string, string)[0]));
        }

        [Fact]
        public void RecallAt10UsesExpectedSizeCappedDenominator()
        {
            Assert.Equal(1.0, EvalProtocol.RecallAt10(new[] { "a.jpg" }, new[] { "b.jpg", "a.jpg" }));
            Assert.Equal(0.0, EvalProtocol.RecallAt10(new[] { "z.jpg" }, new[] { "a.jpg" }));
            Assert.Equal(0.5, EvalProtocol.RecallAt10(new[] { "a.jpg", "b.jpg" }, new[] { "a.jpg" }));
            // 15 expected, top-10 all hits: the min(10, n) denominator caps recall at 1.0, not 10/15
            Assert.Equal(1.0, EvalProtocol.RecallAt10(
                Enumerable.Range(0, 15).Select(i => $"p{i}.jpg").ToList(),
                Enumerable.Range(0, 10).Select(i => $"p{i}.jpg").ToList()));
        }

        [Fact]
        public void EvaluateTagMatchesScoresPrecisionAndPerPhotoHitRate()
        {
            var perPhoto = new List<(IReadOnlyList<string> Gold, IReadOnlyList<string> Predicted)>
            {
                (new[] { "dog", "beach" }, new[] { "golden retriever", "cat" }),
                (new[] { "sunset" }, new[] { "dusk sky" }),
            };
            var aliases = new[] { ("retriever", "dog") };

            var metrics = EvalProtocol.EvaluateTagMatches(perPhoto, aliases);

            // 3 predictions, 1 corroborated ("golden retriever" ~ "dog" via alias);
            // photo hit only in photo 1.
            Assert.Equal(1.0 / 3, metrics.Precision, 9);
            Assert.Equal(0.5, metrics.HitRate, 9);
            Assert.Equal(2, metrics.Photos);
        }

        [Fact]
        public void PairF1ScoresSameClassAtThreshold()
        {
            var pairs = new[]
            {
                (Same: true, Cosine: 0.60),
                (Same: true, Cosine: 0.40),
                (Same: false, Cosine: 0.90),
                (Same: false, Cosine: 0.10),
            };

            var metrics = EvalProtocol.PairF1(pairs, 0.45);

            // tp=1 (0.60), fn=1 (0.40), fp=1 (0.90)
            Assert.Equal(0.5, metrics.Precision, 9);
            Assert.Equal(0.5, metrics.Recall, 9);
            Assert.Equal(0.5, metrics.F1, 9);
            Assert.Equal(4, metrics.Pairs);
        }

        [Fact]
        public void LoadFacePairsParsesLabelsAndSkipsComments()
        {
            var path = Path.Combine(_dir, "pairs.txt");
            File.WriteAllText(path, """
                # comment
                same	a.jpg	b.jpg
                diff	a.jpg	c.jpg
                """);

            var pairs = EvalProtocol.LoadFacePairs(path);

            Assert.Equal(2, pairs.Count);
            Assert.True(pairs[0].Same);
            Assert.False(pairs[1].Same);
            Assert.Equal(("a.jpg", "c.jpg"), (pairs[1].PhotoA, pairs[1].PhotoB));
        }

        [Fact]
        public void MetricsRoundTripThroughJson()
        {
            var metrics = new EvalMetrics(
                EvalProtocol.MetricsSchema, "2027-01-01T00:00:00Z", "album",
                new TextRecallMetrics(0.7, new Dictionary<string, double> { ["title"] = 0.9 }, 100),
                new TagMatchMetrics(0.5, 0.38, 400),
                null,
                new Dictionary<string, string> { ["clip"] = "clip-vit-base-patch16" });

            var loaded = EvalProtocol.LoadMetrics(Write("metrics.json", EvalProtocol.SerializeMetrics(metrics)));

            Assert.Equal(0.7, loaded.TextRecall!.Overall, 9);
            Assert.Equal(0.9, loaded.TextRecall.ByFamily["title"], 9);
            Assert.Equal(0.38, loaded.TagMatch!.HitRate, 9);
            Assert.Null(loaded.FacePairs);
            Assert.Equal("clip-vit-base-patch16", loaded.Models["clip"]);
        }

        [Fact]
        public void CheckRegressionFailsOnlyOnHeadlineDropsBeyondTolerance()
        {
            var baseline = Metrics(0.70, 0.40, 1.00);
            var withinTolerance = Metrics(0.685, 0.39, 0.98);
            var regressed = Metrics(0.55, 0.41, 1.00);

            Assert.Empty(EvalProtocol.CheckRegression(withinTolerance, baseline));
            Assert.Single(EvalProtocol.CheckRegression(regressed, baseline));
        }

        [Fact]
        public void MissingMetricSectionsNeverTriggerRegressionFailures()
        {
            var baseline = Metrics(0.70, 0.40, 1.00);
            var current = new EvalMetrics(1, "t", "album", null, null, null, new Dictionary<string, string>());

            Assert.Empty(EvalProtocol.CheckRegression(current, baseline));
        }

        [Fact]
        public void CommittedQuerySuiteParsesAndCoversAllFamilies()
        {
            var (queries, aliases, pairs) = LoadFrozenSuite();

            Assert.True(queries.Count >= 100, $"expected >= 100 queries, found {queries.Count}");
            var families = queries.GroupBy(q => q.Family).ToDictionary(g => g.Key, g => g.Count());
            foreach (var family in new[] { "title", "keyword", "combo", "rare" })
                Assert.True(families.GetValueOrDefault(family) >= 10, $"family {family} under-represented");
            Assert.All(queries, q => Assert.True(q.ExpectedFiles.Count <= 20, $"{q.Id} expected set too large"));
            Assert.True(aliases.Count > 10);
            Assert.Contains(pairs, p => p.Same);
            Assert.Contains(pairs, p => !p.Same);
        }

        [Fact]
        public void FrozenQueryIdsAreUnique()
        {
            var (queries, _, _) = LoadFrozenSuite();
            Assert.Equal(queries.Count, queries.Select(q => q.Id).Distinct().Count());
        }

        private static (IReadOnlyList<EvalQuery>, IReadOnlyList<(string Pred, string Keyword)>, IReadOnlyList<FacePair>) LoadFrozenSuite()
        {
            var repoRoot = FindRepoRoot();
            return (
                EvalProtocol.LoadQueries(Path.Combine(repoRoot, "eval", "queries-v1.jsonl")),
                EvalProtocol.LoadAliasMap(Path.Combine(repoRoot, "eval", "tag-aliases-v1.txt")),
                EvalProtocol.LoadFacePairs(Path.Combine(repoRoot, "eval", "face-pairs-v1.txt")));
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "ROADMAP.md"))) dir = dir.Parent;
            return dir!.FullName;
        }

        private static EvalMetrics Metrics(double recall, double hitRate, double pairF1) =>
            new(1, "t", "album",
                new TextRecallMetrics(recall, new Dictionary<string, double>(), 100),
                new TagMatchMetrics(0.5, hitRate, 400),
                new FacePairMetrics(1, 1, pairF1, 6, 0.45),
                new Dictionary<string, string>());

        private string Write(string name, string content)
        {
            var path = Path.Combine(_dir, name);
            File.WriteAllText(path, content);
            return path;
        }

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        }
    }
}
