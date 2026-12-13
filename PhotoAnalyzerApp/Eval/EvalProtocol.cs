using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

using PhotoAnalyzer;

namespace PhotoAnalyzer.Eval
{
    public sealed record EvalQuery(string Id, string Family, string Query, IReadOnlyList<string> ExpectedFiles);

    public sealed record FacePair(string Label, bool Same, string PhotoA, string PhotoB);

    public sealed record TextRecallMetrics(double Overall, IReadOnlyDictionary<string, double> ByFamily, int Queries);

    public sealed record TagMatchMetrics(double Precision, double HitRate, int Photos);

    public sealed record FacePairMetrics(double Precision, double Recall, double F1, int Pairs, double Threshold);

    public sealed record EvalMetrics(
        int Schema,
        string GeneratedUtc,
        string Album,
        TextRecallMetrics? TextRecall,
        TagMatchMetrics? TagMatch,
        FacePairMetrics? FacePairs,
        IReadOnlyDictionary<string, string> Models,
        TagMatchMetrics? ConceptTagMatch = null);

    public static class EvalProtocol
    {
        public const int MetricsSchema = 1;

        public static IReadOnlyList<EvalQuery> LoadQueries(string path)
        {
            var queries = new List<EvalQuery>();
            foreach (var line in File.ReadLines(path))
            {
                if (line.Trim().Length == 0) continue;
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                var expected = root.GetProperty("expected").EnumerateArray()
                    .Select(e => e.GetString()!).ToList();
                var query = new EvalQuery(
                    root.GetProperty("id").GetString()!,
                    root.GetProperty("family").GetString()!,
                    root.GetProperty("query").GetString()!,
                    expected);
                if (query.Query.Trim().Length == 0 || query.ExpectedFiles.Count == 0)
                    throw new InvalidDataException($"query {query.Id}: empty query text or expected set");
                queries.Add(query);
            }
            if (queries.Count == 0) throw new InvalidDataException($"no queries in {path}");
            return queries;
        }

        public static IReadOnlyList<FacePair> LoadFacePairs(string path)
        {
            var pairs = new List<FacePair>();
            foreach (var raw in File.ReadLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                var parts = line.Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 3 || (parts[0] != "same" && parts[0] != "diff"))
                    throw new InvalidDataException($"bad face-pair line: {raw}");
                pairs.Add(new FacePair(parts[0], parts[0] == "same", parts[1], parts[2]));
            }
            if (pairs.Count == 0) throw new InvalidDataException($"no face pairs in {path}");
            return pairs;
        }

        public static IReadOnlyList<(string Pred, string Keyword)> LoadAliasMap(string path)
        {
            var aliases = new List<(string, string)>();
            foreach (var raw in File.ReadLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                var arrow = line.IndexOf("=>", StringComparison.Ordinal);
                if (arrow <= 0) throw new InvalidDataException($"bad alias line: {raw}");
                aliases.Add((NormalizeTag(line[..arrow]), NormalizeTag(line[(arrow + 2)..])));
            }
            return aliases;
        }

        public static string NormalizeTag(string value)
        {
            var chars = value.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray();
            return string.Join(' ', new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }

        public static bool TagsMatch(string predicted, string keyword, IReadOnlyList<(string Pred, string Keyword)> aliases)
        {
            var pred = NormalizeTag(predicted);
            var kw = NormalizeTag(keyword);
            if (pred.Length == 0 || kw.Length == 0) return false;
            if (ContainsWords(pred, kw) || ContainsWords(kw, pred)) return true;
            return aliases.Any(a => pred.Contains(a.Pred, StringComparison.Ordinal) &&
                                    kw.Contains(a.Keyword, StringComparison.Ordinal));
        }

        public static double RecallAt10(IReadOnlyList<string> expectedFiles, IReadOnlyList<string> rankedFiles)
        {
            if (expectedFiles.Count == 0) throw new ArgumentException("expected set must not be empty", nameof(expectedFiles));
            var top = rankedFiles.Take(10).ToHashSet(StringComparer.Ordinal);
            var hits = expectedFiles.Count(top.Contains);
            return hits / Math.Min(10.0, expectedFiles.Count);
        }

        public static TagMatchMetrics EvaluateTagMatches(
            IReadOnlyList<(IReadOnlyList<string> Gold, IReadOnlyList<string> Predicted)> perPhoto,
            IReadOnlyList<(string Pred, string Keyword)> aliases)
        {
            int matchedPredictions = 0, totalPredictions = 0, photosWithHit = 0;
            foreach (var (gold, predicted) in perPhoto)
            {
                var photoHit = false;
                foreach (var prediction in predicted)
                {
                    totalPredictions++;
                    if (gold.Any(g => TagsMatch(prediction, g, aliases)))
                    {
                        matchedPredictions++;
                        photoHit = true;
                    }
                }
                if (photoHit) photosWithHit++;
            }
            // Micro precision = share of predictions visually corroborated by metadata keywords.
            // Hit rate = share of photos with >=1 corroborated tag ("loose agreement").
            // Recall against full keyword lists is deliberately not computed: gold carries
            // ~25 context words per photo (moods, places, seasons) no top-5 vision tag can cover.
            return new TagMatchMetrics(
                totalPredictions == 0 ? 0 : (double)matchedPredictions / totalPredictions,
                perPhoto.Count == 0 ? 0 : (double)photosWithHit / perPhoto.Count,
                perPhoto.Count);
        }

        public static FacePairMetrics PairF1(IReadOnlyList<(bool Same, double Cosine)> pairs, double threshold)
        {
            int tp = 0, fp = 0, fn = 0;
            foreach (var (same, cosine) in pairs)
            {
                var predicted = cosine >= threshold;
                if (predicted && same) tp++;
                else if (predicted) fp++;
                else if (same) fn++;
            }
            double precision = tp + fp == 0 ? 0 : (double)tp / (tp + fp);
            double recall = tp + fn == 0 ? 0 : (double)tp / (tp + fn);
            double f1 = precision + recall == 0 ? 0 : 2 * precision * recall / (precision + recall);
            return new FacePairMetrics(precision, recall, f1, pairs.Count, threshold);
        }

        public static string SerializeMetrics(EvalMetrics metrics) =>
            JsonSerializer.Serialize(metrics, EvalWriteJsonContext.Default.EvalMetrics);

        public static EvalMetrics LoadMetrics(string path) =>
            JsonSerializer.Deserialize(File.ReadAllText(path), AppJsonContext.Default.EvalMetrics)
            ?? throw new InvalidDataException($"empty metrics file: {path}");

        public static IReadOnlyList<string> CheckRegression(EvalMetrics current, EvalMetrics baseline, double tolerance = 0.02)
        {
            var failures = new List<string>();
            if (current.TextRecall != null && baseline.TextRecall != null &&
                current.TextRecall.Overall < baseline.TextRecall.Overall - tolerance)
                failures.Add($"text recall@10 {current.TextRecall.Overall:P1} < baseline {baseline.TextRecall.Overall:P1} - {tolerance:P1}");
            if (current.TagMatch != null && baseline.TagMatch != null &&
                current.TagMatch.HitRate < baseline.TagMatch.HitRate - tolerance)
                failures.Add($"tag hit rate {current.TagMatch.HitRate:P1} < baseline {baseline.TagMatch.HitRate:P1} - {tolerance:P1}");
            if (current.FacePairs != null && baseline.FacePairs != null &&
                current.FacePairs.F1 < baseline.FacePairs.F1 - tolerance)
                failures.Add($"face pair F1 {current.FacePairs.F1:P1} < baseline {baseline.FacePairs.F1:P1} - {tolerance:P1}");
            return failures;
        }

        private static bool ContainsWords(string haystack, string words) =>
            haystack == words ||
            haystack.StartsWith(words + " ", StringComparison.Ordinal) ||
            haystack.EndsWith(" " + words, StringComparison.Ordinal) ||
            haystack.Contains(" " + words + " ", StringComparison.Ordinal);
    }
}
