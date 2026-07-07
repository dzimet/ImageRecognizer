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
    }
}
