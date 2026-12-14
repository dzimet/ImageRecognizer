using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using PhotoAnalyzer.Interfaces;
using PhotoAnalyzer.Models;

namespace PhotoAnalyzer.Implementations
{
    // CLIP ViT-B/16 image tower (openai/clip-vit-base-patch16 weights, standalone ONNX).
    // pixel_values [1,3,224,224] -> image_embeds [1,512]; embeddings are L2-normalized so
    // cosine similarity == dot product.
    public sealed class ClipImageEmbedder : IImageEmbedder, IDisposable
    {
        public const string ModelVersion = "clip-vit-base-patch16";

        private const int InputSize = 224;
        private static readonly float[] Mean = { 0.48145466f, 0.4578275f, 0.40821073f };
        private static readonly float[] Std = { 0.26862954f, 0.26130258f, 0.27577711f };

        private readonly IImageDecoder _decoder;
        private readonly Lazy<InferenceSession> _session;
        private string InputName => _session.Value.InputMetadata.Keys.Single();

        public ClipImageEmbedder(IImageDecoder decoder)
            : this(decoder, null)
        {
        }

        public ClipImageEmbedder(IImageDecoder decoder, string? modelPath)
        {
            _decoder = decoder;
            _session = new Lazy<InferenceSession>(() => new InferenceSession(ModelLocator.Resolve(modelPath, "clip-vit-base-patch16-vision.onnx")));
            
        }

        public Task<float[]> EmbedAsync(string filePath)
        {
            var tensor = ToInputTensor(_decoder.LoadRgbCenterCrop(filePath, InputSize));

            using var results = _session.Value.Run(new[] { NamedOnnxValue.CreateFromTensor(InputName, tensor) });
            var output = results.First().AsTensor<float>();

            var embedding = new float[output.Dimensions[1]];
            for (var i = 0; i < embedding.Length; i++)
                embedding[i] = output.GetValue(i);

            return Task.FromResult(FaceMath.L2Normalize(embedding));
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
                    tensor[0, 0, y, x] = (rgb[i] / 255f - Mean[0]) / Std[0];
                    tensor[0, 1, y, x] = (rgb[i + 1] / 255f - Mean[1]) / Std[1];
                    tensor[0, 2, y, x] = (rgb[i + 2] / 255f - Mean[2]) / Std[2];
                }
            }
            return tensor;
        }

        public void Dispose() { if (_session.IsValueCreated) _session.Value.Dispose(); }
    }
}
