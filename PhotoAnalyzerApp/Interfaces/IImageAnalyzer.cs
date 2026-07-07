using System;
using System.Threading.Tasks;

namespace PhotoAnalyzer.Interfaces
{
    public interface IImageAnalyzer
    {
        Task<ImageAnalysisResult> AnalyzeAsync(string filePath);
    }
}
