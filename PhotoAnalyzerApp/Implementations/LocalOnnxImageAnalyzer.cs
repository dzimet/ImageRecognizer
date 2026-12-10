using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using PhotoAnalyzer.Interfaces;
using PhotoAnalyzer.Models;

namespace PhotoAnalyzer.Implementations
{
    public class LocalOnnxImageAnalyzer : IImageAnalyzer, IDisposable
    {
        private const int InputSize = 224;
        private const int TopK = 5;

        private readonly IImageDecoder _decoder;
        private readonly InferenceSession _session;
        private readonly string _inputName;
        private readonly string[] _labels;

        public LocalOnnxImageAnalyzer(IImageDecoder decoder)
            : this(decoder, null, null)
        {
        }

        public LocalOnnxImageAnalyzer(IImageDecoder decoder, string? modelPath, string? labelsPath)
        {
            _decoder = decoder;
            _labels = File.ReadAllLines(ResolveAsset(labelsPath, "imagenet_classes.txt"));
            _session = new InferenceSession(ResolveAsset(modelPath, "mobilenetv2-7.onnx"));
            _inputName = _session.InputMetadata.Keys.Single();
        }

        public Task<ImageAnalysisResult> AnalyzeAsync(string filePath)
        {
            var tensor = ToInputTensor(_decoder.LoadRgb(filePath, InputSize, InputSize));

            using var results = _session.Run(new[] { NamedOnnxValue.CreateFromTensor(_inputName, tensor) });
            var scores = ToProbabilities(results.First().AsTensor<float>());

            var tags = Enumerable.Range(0, scores.Length)
                .OrderByDescending(i => scores[i])
                .Take(TopK)
                .Select(i => new Tag(i < _labels.Length ? _labels[i] : $"class_{i}", scores[i]))
                .ToList();

            return Task.FromResult(new ImageAnalysisResult(filePath, tags));
        }

        private static float[] ToProbabilities(Tensor<float> logits)
        {
            var values = new float[(int)logits.Length];
            var max = float.MinValue;
            for (var i = 0; i < values.Length; i++)
            {
                values[i] = logits.GetValue(i);
                if (values[i] > max) max = values[i];
            }

            double sum = 0;
            for (var i = 0; i < values.Length; i++)
            {
                values[i] = (float)Math.Exp(values[i] - max);
                sum += values[i];
            }
            for (var i = 0; i < values.Length; i++)
                values[i] /= (float)sum;
            return values;
        }

        private static DenseTensor<float> ToInputTensor(RgbImage image)
        {
            var tensor = new DenseTensor<float>(new[] { 1, 3, InputSize, InputSize });
            var rgb = image.Rgb.Span;
            for (var y = 0; y < InputSize; y++)
            {
                for (var x = 0; x < InputSize; x++)
                {
                    var i = (y * InputSize + x) * 3;
                    tensor[0, 0, y, x] = rgb[i] / 255f;
                    tensor[0, 1, y, x] = rgb[i + 1] / 255f;
                    tensor[0, 2, y, x] = rgb[i + 2] / 255f;
                }
            }
            return tensor;
        }

        private static string ResolveAsset(string? explicitPath, string fileName)
        {
            if (explicitPath != null) return explicitPath;

            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (var depth = 0; depth < 8 && dir != null; depth++, dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "models", fileName);
                if (File.Exists(candidate)) return candidate;
            }

            throw new FileNotFoundException(
                $"'{fileName}' not found in any models/ directory. Run scripts/get-model.sh first.");
        }

        public void Dispose() => _session.Dispose();
    }
}
