using System;
using System.Linq;
using PhotoAnalyzer.Interfaces;
using PhotoAnalyzer.Models;

namespace PhotoAnalyzer.Implementations
{
    public class SimpleTemplateGenerator : IDescriptionGenerator
    {
        public string GenerateDescription(ImageAnalysisResult result)
        {
            if(result.Tags == null || !result.Tags.Any())
                return "No tags detected.";
            var parts = result.Tags.Select(t => $"{t.Name} ({(int)(t.Confidence*100)}%)");
            return $"This photo shows {string.Join(", ", parts)}.";
        }

        // Names ordered by confidence; null entries count as unrecognized people.
        public static string GeneratePeopleLine(IReadOnlyList<string?> matchedNames)
        {
            var known = matchedNames.Where(n => n != null).Distinct().ToList();
            var unknown = matchedNames.Count(n => n == null);

            if (known.Count == 0 && unknown == 0) return "";
            var unknownText = unknown == 1 ? "1 unrecognized person" : $"{unknown} unrecognized people";

            if (known.Count == 0) return $"With {unknownText}.";
            if (unknown == 0) return $"With: {string.Join(", ", known)}.";
            return $"With: {string.Join(", ", known)} and {unknownText}.";
        }
    }
}
