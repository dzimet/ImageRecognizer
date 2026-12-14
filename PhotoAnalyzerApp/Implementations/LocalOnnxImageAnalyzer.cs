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
        public const string ModelVersion = "mobilenetv2";

        private const int InputSize = 224;
        private const int TopK = 5;

        private readonly IImageDecoder _decoder;
        private readonly Lazy<InferenceSession> _session;
        private string InputName => _session.Value.InputMetadata.Keys.Single();
        private readonly string[] _labels;

        public LocalOnnxImageAnalyzer(IImageDecoder decoder)
            : this(decoder, null, null)
        {
        }

        public LocalOnnxImageAnalyzer(IImageDecoder decoder, string? modelPath, string? labelsPath)
        {
            _decoder = decoder;
            _labels = File.ReadAllLines(ModelLocator.Resolve(labelsPath, "imagenet_classes.txt"));
            _session = new Lazy<InferenceSession>(() => new InferenceSession(ModelLocator.Resolve(modelPath, "mobilenetv2-7.onnx")));
            
        }

        public Task<ImageAnalysisResult> AnalyzeAsync(string filePath)
        {
            var tensor = ToInputTensor(_decoder.LoadRgb(filePath, InputSize, InputSize));

            using var results = _session.Value.Run(new[] { NamedOnnxValue.CreateFromTensor(InputName, tensor) });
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

        public void Dispose() { if (_session.IsValueCreated) _session.Value.Dispose(); }
    }
}
