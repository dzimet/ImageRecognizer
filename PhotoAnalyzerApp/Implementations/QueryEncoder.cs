using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PhotoAnalyzer.Interfaces;

namespace PhotoAnalyzer.Implementations
{
    public static class QueryEncoder
    {
        public static readonly string[] EnsembleTemplates =
        {
            "{0}",
            "a photo of {0}",
            "a photo showing {0}",
            "a picture of {0}",
        };

        public const int ExpandK = 5;
        public const double ExpandMinCos = 0.60;

        public static async Task<float[][]> EncodeConceptMaxAsync(IClipTextEmbedder embedder, ClipConceptTagger? tagger, string query)
        {
            var raw = await embedder.EmbedTextAsync(query);
            if (tagger == null) return new[] { raw };

            var related = tagger.NearestConcepts(raw, ExpandK, ExpandMinCos);
            if (related.Count == 0) return new[] { raw };

            var expanded = await embedder.EmbedTextAsync(query + ", " + string.Join(", ", related));
            return new[] { raw, expanded };
        }

        public static async Task<float[]> EncodeMeanAsync(IClipTextEmbedder embedder, string query)
        {
            var variants = new List<float[]>(EnsembleTemplates.Length);
            foreach (var template in EnsembleTemplates)
                variants.Add(FaceMath.L2Normalize(await embedder.EmbedTextAsync(string.Format(template, query))));

            var dim = variants[0].Length;
            var mean = new float[dim];
            foreach (var v in variants)
                for (var i = 0; i < dim; i++)
                    mean[i] += v[i];
            return FaceMath.L2Normalize(mean);
        }

        public static async Task<float[][]> EncodeVariantsAsync(IClipTextEmbedder embedder, string query)
        {
            var variants = new List<float[]>(EnsembleTemplates.Length);
            foreach (var template in EnsembleTemplates)
                variants.Add(await embedder.EmbedTextAsync(string.Format(template, query)));
            return variants.ToArray();
        }
    }
}
