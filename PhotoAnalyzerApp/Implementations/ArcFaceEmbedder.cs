using System;
using System.Linq;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using PhotoAnalyzer.Interfaces;
using PhotoAnalyzer.Models;

namespace PhotoAnalyzer.Implementations
{
    // ArcFace face embedding (insightface w600k_r50.onnx). Input: aligned 112x112 RGB,
    // (x-127.5)/128. Returns an L2-normalized 512-d vector.
    public sealed class ArcFaceEmbedder : IFaceEmbedder, IDisposable
    {
        private readonly Lazy<InferenceSession> _session;
        private string InputName => _session.Value.InputMetadata.Keys.Single();

        public ArcFaceEmbedder() : this(ModelLocator.Resolve(null, "w600k_r50.onnx"))
        {
        }

        public ArcFaceEmbedder(string modelPath)
        {
            _session = new Lazy<InferenceSession>(() => new InferenceSession(modelPath));
            
        }

        public float[] EmbedFace(RgbImage aligned112)
        {
            if (aligned112.Width != FaceAlignment.FaceSize || aligned112.Height != FaceAlignment.FaceSize)
                throw new ArgumentException($"Expected {FaceAlignment.FaceSize}x{FaceAlignment.FaceSize} aligned crop.");

            var tensor = new DenseTensor<float>(new[] { 1, 3, aligned112.Height, aligned112.Width });
            var rgb = aligned112.Rgb.Span;
            for (var y = 0; y < aligned112.Height; y++)
            {
                for (var x = 0; x < aligned112.Width; x++)
                {
                    var i = (y * aligned112.Width + x) * 3;
                    tensor[0, 0, y, x] = (rgb[i] - 127.5f) / 128f;
                    tensor[0, 1, y, x] = (rgb[i + 1] - 127.5f) / 128f;
                    tensor[0, 2, y, x] = (rgb[i + 2] - 127.5f) / 128f;
                }
            }

            using var results = _session.Value.Run(new[] { NamedOnnxValue.CreateFromTensor(InputName, tensor) });
            var output = results.First().AsTensor<float>();
            var vector = new float[(int)output.Length];
            for (var i = 0; i < vector.Length; i++)
                vector[i] = output.GetValue(i);
            return FaceMath.L2Normalize(vector);
        }

        public void Dispose() { if (_session.IsValueCreated) _session.Value.Dispose(); }
    }
}
