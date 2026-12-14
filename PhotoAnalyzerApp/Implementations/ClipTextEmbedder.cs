using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using PhotoAnalyzer.Interfaces;

namespace PhotoAnalyzer.Implementations
{
    // CLIP ViT-B/16 text tower (companion of ClipImageEmbedder; same model family version).
    // input_ids/attention_mask [1,77] int64 -> text_embeds [1,512]; output is L2-normalized
    // so it is directly comparable with stored image embeddings.
    public sealed class ClipTextEmbedder : IClipTextEmbedder, IDisposable
    {
        public const string ModelVersion = ClipImageEmbedder.ModelVersion;

        private readonly Lazy<(ClipBpeTokenizer Tokenizer, InferenceSession Session)> _runtime;

        public ClipTextEmbedder(string? modelPath = null)
        {
            _runtime = new Lazy<(ClipBpeTokenizer, InferenceSession)>(() =>
            {
            var model = ModelLocator.Resolve(modelPath, "clip-vit-base-patch16-text.onnx");

            // tokenizer assets are kept next to the model by scripts/get-model.sh
            var dir = Path.GetDirectoryName(model)
                      ?? throw new InvalidOperationException($"unexpected model path: {model}");
            var vocab = Path.Combine(dir, "clip-vocab.json");
            var merges = Path.Combine(dir, "clip-merges.txt");
            if (!File.Exists(vocab) || !File.Exists(merges))
                throw new FileNotFoundException(
                    "CLIP tokenizer files (clip-vocab.json, clip-merges.txt) not found next to the " +
                    "text model. Run scripts/get-model.sh first.");

            return (new ClipBpeTokenizer(vocab, merges), new InferenceSession(model));
            });
        }

        public Task<float[]> EmbedTextAsync(string text)
        {
            var (ids, mask) = _runtime.Value.Tokenizer.Encode(text);
            var idTensor = new DenseTensor<long>(ids.Select(x => (long)x).ToArray(), new[] { 1, ClipBpeTokenizer.ContextLength });
            var maskTensor = new DenseTensor<long>(mask.Select(x => (long)x).ToArray(), new[] { 1, ClipBpeTokenizer.ContextLength });

            using var results = _runtime.Value.Session.Run(new[]
            {
                NamedOnnxValue.CreateFromTensor("input_ids", idTensor),
                NamedOnnxValue.CreateFromTensor("attention_mask", maskTensor),
            });
            var output = results.First().AsTensor<float>();

            var embedding = new float[output.Dimensions[1]];
            for (var i = 0; i < embedding.Length; i++)
                embedding[i] = output.GetValue(i);

            return Task.FromResult(FaceMath.L2Normalize(embedding));
        }

        public void Dispose() { if (_runtime.IsValueCreated) _runtime.Value.Session.Dispose(); }
    }
}
