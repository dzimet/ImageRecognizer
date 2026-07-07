using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using PhotoAnalyzer.Interfaces;
using PhotoAnalyzer.Models;
using Microsoft.ML.OnnxRuntime;

namespace PhotoAnalyzer.Implementations
{
    public class LocalOnnxImageAnalyzer : IImageAnalyzer
    {
        private readonly InferenceSession _session;

        public LocalOnnxImageAnalyzer()
        {
            // NOTE: In a real implementation you would load the ONNX model file here.
            // For now, we just throw to indicate this is not yet implemented.
            throw new NotImplementedException("ONNX inference session initialization is pending.");
        }

        public Task<ImageAnalysisResult> AnalyzeAsync(string filePath)
        {
            // Stub implementation returning placeholder tag.
            var tags = new List<Tag>
            {
                new Tag("placeholder", 0.0)
            };
            return Task.FromResult(new ImageAnalysisResult(filePath, tags));
        }
    }
}
