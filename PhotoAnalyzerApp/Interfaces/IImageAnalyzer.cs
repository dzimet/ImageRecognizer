using System;
using System.Threading.Tasks;
using PhotoAnalyzer.Models;

namespace PhotoAnalyzer.Interfaces
{
    public interface IImageAnalyzer
    {
        Task<ImageAnalysisResult> AnalyzeAsync(string filePath);
    }
}
