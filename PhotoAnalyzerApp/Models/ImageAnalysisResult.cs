using System.Collections.Generic;

namespace PhotoAnalyzer.Models
{
    public record ImageAnalysisResult(
        string FilePath,
        IReadOnlyList<Tag> Tags);
}
