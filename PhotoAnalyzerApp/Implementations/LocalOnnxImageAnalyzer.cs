using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using PhotoAnalyzer.Interfaces;
using PhotoAnalyzer.Models;

namespace PhotoAnalyzer.Implementations
{
    public class LocalOnnxImageAnalyzer : IImageAnalyzer
    {
        // TODO: load the ONNX model file and create an InferenceSession here once the model is available (see design doc).
        public LocalOnnxImageAnalyzer()
        {
        }

        public Task<ImageAnalysisResult> AnalyzeAsync(string filePath)
        {
            // Stub implementation returning placeholder tag until ONNX inference is wired up.
            var tags = new List<Tag>
            {
                new Tag("placeholder", 0.0)
            };
            return Task.FromResult(new ImageAnalysisResult(filePath, tags));
        }
    }
}
