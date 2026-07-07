using PhotoAnalyzer.Models;

namespace PhotoAnalyzer.Interfaces
{
    public interface IDescriptionGenerator
    {
        string GenerateDescription(ImageAnalysisResult result);
    }
}
