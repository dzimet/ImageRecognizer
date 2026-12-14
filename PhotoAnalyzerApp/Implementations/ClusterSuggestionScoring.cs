using System;
using System.Collections.Generic;
using System.Linq;
using PhotoAnalyzer.Interfaces;

namespace PhotoAnalyzer.Implementations
{
    // DB-free, model-free ranking for review suggestions (P3-5). A cluster is a
    // group of unmatched faces; we rank candidate identities by blending the best
    // whole-cluster embedding similarity with temporal locality, so the first
    // suggestion is usually the right one. Kept side-effect free so the blend is
    // unit-testable without ONNX sessions or SQLite.
    public static class ClusterSuggestionScoring
    {
        // Temporal locality is a nudge, not a driver: it can only lift a
        // candidate's confidence toward 1.0, weighted so a genuine similarity gap
        // between two candidates is rarely overturned.
        public const double TemporalWeight = 0.12;

        // Day-scale over which two photos stop reinforcing each other (a shoot,
        // a vacation, a wedding live here; a month is a soft horizon).
        public const double TemporalDecayDays = 21.0;

        // Only the strongest similarity candidates get a temporal lookup, so the
        // (potentially many) unranked identities cost nothing.
        public const int SimilarityShortlist = 24;

        // Gaussian-style decay of "same event" closeness with days between shots.
        public static double Closeness(double absDeltaDays)
        {
            if (absDeltaDays <= 0) return 1.0;
            return Math.Exp(-absDeltaDays / TemporalDecayDays);
        }

        // Mean, over each timed cluster photo, of how close its nearest person
        // photo is in time. 0 when either side has no timestamps, which degrades
        // ranking to pure similarity (a safe no-op).
        public static double TemporalScore(IReadOnlyList<DateTime> clusterTimes, IReadOnlyList<DateTime> personTimes)
        {
            if (clusterTimes.Count == 0 || personTimes.Count == 0) return 0.0;

            double sum = 0;
            foreach (var cluster in clusterTimes)
            {
                double best = 0;
                foreach (var person in personTimes)
                {
                    var closeness = Closeness(Math.Abs((cluster - person).TotalDays));
                    if (closeness > best) best = closeness;
                    if (best >= 1.0) break;
                }
                sum += best;
            }
            return sum / clusterTimes.Count;
        }

        // Confidence blends similarity with temporal support. The (1 - s) term
        // means time only closes the gap that similarity left open, and never
        // pushes a candidate above 1.0 or rewards a negative match.
        public static double Confidence(double similarity, double temporalScore)
        {
            var s = similarity < 0 ? 0 : (similarity > 1 ? 1 : similarity);
            var t = temporalScore < 0 ? 0 : (temporalScore > 1 ? 1 : temporalScore);
            return s + TemporalWeight * t * (1 - s);
        }

        // Best-per-person similarity across the whole cluster (not just its first
        // face), then temporal blend over a similarity shortlist.
        public static IReadOnlyList<ClusterSuggestion> Rank(
            IReadOnlyList<(string PhotoPath, float[] Embedding)> clusterFaces,
            IReadOnlyList<(string Name, float[] Embedding)> templates,
            Func<IReadOnlyList<string>, IReadOnlyList<DateTime?>> clusterTimes,
            Func<string, IReadOnlyList<DateTime>> personTimes,
            int topN)
        {
            var bestSimilarity = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var (name, template) in templates)
            {
                double best = double.MinValue;
                foreach (var face in clusterFaces)
                {
                    var similarity = FaceMath.CosineSimilarity(face.Embedding, template);
                    if (similarity > best) best = similarity;
                }
                if (best == double.MinValue) continue;
                if (!bestSimilarity.TryGetValue(name, out var current) || best > current)
                    bestSimilarity[name] = best;
            }

            if (bestSimilarity.Count == 0) return Array.Empty<ClusterSuggestion>();

            var timed = clusterTimes(clusterFaces.Select(f => f.PhotoPath).ToList())
                .Where(t => t.HasValue)
                .Select(t => t!.Value)
                .ToList();

            return bestSimilarity
                .OrderByDescending(kv => kv.Value)
                .Take(SimilarityShortlist)
                .Select(kv =>
                {
                    var similarity = kv.Value;
                    var temporal = TemporalScore(timed, personTimes(kv.Key));
                    return new ClusterSuggestion(
                        kv.Key,
                        Math.Round(similarity, 6),
                        Math.Round(temporal, 6),
                        Math.Round(Confidence(similarity, temporal), 6));
                })
                .OrderByDescending(s => s.Confidence)
                .ThenByDescending(s => s.Similarity)
                .ThenBy(s => s.Name, StringComparer.Ordinal)
                .Take(topN)
                .ToList();
        }
    }
}
