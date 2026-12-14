using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using PhotoAnalyzer.Interfaces;
using PhotoAnalyzer.Models;

namespace PhotoAnalyzer.Implementations
{
    // SCRFD face detection (insightface det_10g.onnx). Input: letterboxed RGB, (x-127.5)/128.
    // Output coordinates are in the letterbox pixel space of the source.
    public sealed class ScrfdFaceDetector : IFaceDetector, IDisposable
    {
        private readonly Lazy<InferenceSession> _session;
        private string InputName => _session.Value.InputMetadata.Keys.Single();

        public ScrfdFaceDetector() : this(ModelLocator.Resolve(null, "det_10g.onnx"))
        {
        }

        public ScrfdFaceDetector(string modelPath)
        {
            _session = new Lazy<InferenceSession>(() => new InferenceSession(modelPath));
            
        }

        public IReadOnlyList<FaceDetection> DetectFaces(LetterboxDecode source, float scoreThreshold = 0.5f, float nmsThreshold = 0.4f)
            => DetectFacesCore(source, scoreThreshold, nmsThreshold);

        public IReadOnlyList<FaceDetection> DetectFaces(LetterboxDecode source)
            => DetectFacesCore(source, 0.5f, 0.4f);

        private List<FaceDetection> DetectFacesCore(LetterboxDecode source, float scoreThreshold, float nmsThreshold)
        {
            var size = source.Image.Width;
            var tensor = ToInputTensor(source.Image);

            using var results = _session.Value.Run(new[] { NamedOnnxValue.CreateFromTensor(InputName, tensor) }, _session.Value.OutputNames);

            var byStride = new Dictionary<int, (Tensor<float> Score, Tensor<float> Bbox, Tensor<float> Kps)>();
            foreach (var value in results)
            {
                var t = value.AsTensor<float>();
                var dims = t.Dimensions.ToArray();
                var last = dims[^1];
                if (last != 1 && last != 4 && last != 10) continue;
                var anchors = (int)(t.Length / last);
                var stride = InferStride(size, anchors);
                var entry = byStride.TryGetValue(stride, out var e) ? e : default;
                entry = last switch
                {
                    1 => (t, entry.Bbox, entry.Kps),
                    4 => (entry.Score, t, entry.Kps),
                    _ => (entry.Score, entry.Bbox, t),
                };
                byStride[stride] = entry;
            }

            var candidates = new List<(FaceDetection Face, double Ioub)>();
            foreach (var (stride, (scores, bbox, kps)) in byStride)
            {
                if (scores == null || bbox == null) continue;
                var gridSize = (int)Math.Round(Math.Sqrt(scores.Length / 2));
                var gridW = gridSize;
                var gridH = (int)(scores.Length / 2 / gridW);

                for (var flat = 0; flat < scores.Length; flat++)
                {
                    if (scores.GetValue(flat) < scoreThreshold) continue;

                    var col = (flat / 2) % gridW;
                    var row = (flat / 2) / gridW;
                    var cx = (col + 0.5f) * stride;
                    var cy = (row + 0.5f) * stride;

                    var l = bbox.GetValue(flat * 4 + 0) * stride;
                    var t = bbox.GetValue(flat * 4 + 1) * stride;
                    var r = bbox.GetValue(flat * 4 + 2) * stride;
                    var b = bbox.GetValue(flat * 4 + 3) * stride;

                    var landmarks = new float[10];
                    if (kps != null)
                    {
                        for (var k = 0; k < 5; k++)
                        {
                            landmarks[k * 2] = cx + kps.GetValue(flat * 10 + k * 2) * stride;
                            landmarks[k * 2 + 1] = cy + kps.GetValue(flat * 10 + k * 2 + 1) * stride;
                        }
                    }

                    candidates.Add((new FaceDetection(
                        cx - l, cy - t, l + r, t + b, scores.GetValue(flat), landmarks), 0));
                }
            }

            return GreedyNms(candidates.Select(c => c.Face).ToList(), nmsThreshold);
        }

        private static int InferStride(int inputSize, int anchors)
        {
            var cells = (int)Math.Round(Math.Sqrt(anchors / 2.0));
            if (cells < 1 || anchors != cells * cells * 2)
                throw new InvalidOperationException($"Unexpected anchor count {anchors} — model layout not recognized.");
            return inputSize / cells;
        }

        public static List<FaceDetection> GreedyNms(List<FaceDetection> faces, float iouThreshold)
        {
            var kept = new List<FaceDetection>();
            foreach (var face in faces.OrderByDescending(f => f.Score))
            {
                if (kept.All(k => IoU(k, face) <= iouThreshold))
                    kept.Add(face);
            }
            return kept;
        }

        public static double IoU(FaceDetection a, FaceDetection b)
        {
            var x1 = Math.Max(a.X, b.X);
            var y1 = Math.Max(a.Y, b.Y);
            var x2 = Math.Min(a.X + a.Width, b.X + b.Width);
            var y2 = Math.Min(a.Y + a.Height, b.Y + b.Height);
            var inter = Math.Max(0, x2 - x1) * Math.Max(0, y2 - y1);
            if (inter <= 0) return 0;
            var union = a.Width * a.Height + b.Width * b.Height - inter;
            return union <= 0 ? 0 : inter / union;
        }

        private static DenseTensor<float> ToInputTensor(RgbImage image)
        {
            var tensor = new DenseTensor<float>(new[] { 1, 3, image.Height, image.Width });
            var rgb = image.Rgb.Span;
            for (var y = 0; y < image.Height; y++)
            {
                for (var x = 0; x < image.Width; x++)
                {
                    var i = (y * image.Width + x) * 3;
                    tensor[0, 0, y, x] = (rgb[i] - 127.5f) / 128f;
                    tensor[0, 1, y, x] = (rgb[i + 1] - 127.5f) / 128f;
                    tensor[0, 2, y, x] = (rgb[i + 2] - 127.5f) / 128f;
                }
            }
            return tensor;
        }

        public void Dispose() { if (_session.IsValueCreated) _session.Value.Dispose(); }
    }
}
