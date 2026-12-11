using System.Collections.Generic;
using System.Linq;
using PhotoAnalyzer.Models;

namespace PhotoAnalyzer.Implementations
{
    public static class TagFilter
    {
        // Drops tags below the floor. The top tag is always kept so the description
        // never degrades to "No tags detected." on low-confidence photos.
        public static ImageAnalysisResult ApplyScoreFloor(ImageAnalysisResult result, double minScore)
        {
            if (minScore <= 0) return result;

            var kept = result.Tags.Where(t => t.Confidence >= minScore).ToList();
            if (kept.Count == 0 && result.Tags.Count > 0)
                kept.Add(result.Tags[0]);

            return result with { Tags = kept };
        }
    }
}
