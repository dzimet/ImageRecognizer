using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using PhotoAnalyzer.Interfaces;
using PhotoAnalyzer.Models;

namespace PhotoAnalyzer.Implementations
{
    // Detect -> landmark-align (112x112) -> embed. Detections are converted from
    // letterbox space to original-image pixel space before being returned.
    public sealed class OnnxFaceAnalyzer : IFaceAnalyzer
    {
        public const int DetectionSize = 640;

        private readonly IImageDecoder _decoder;
        private readonly IFaceDetector _detector;
        private readonly IFaceEmbedder _embedder;

        public OnnxFaceAnalyzer(IImageDecoder decoder, IFaceDetector detector, IFaceEmbedder embedder)
        {
            _decoder = decoder;
            _detector = detector;
            _embedder = embedder;
        }

        public Task<IReadOnlyList<FaceWithEmbedding>> DetectAndEmbedAsync(string imagePath)
        {
            var letterbox = _decoder.LoadRgbLetterbox(imagePath, DetectionSize);
            var detections = _detector.DetectFaces(letterbox);

            var faces = new List<FaceWithEmbedding>(detections.Count);
            foreach (var detection in detections)
            {
                var original = ToOriginalSpace(detection, letterbox);
                if (original == null) continue;

                var transform = FaceAlignment.EstimateAlignment(detection.Landmarks);
                var crop = FaceAlignment.WarpAffine(letterbox.Image, transform,
                    FaceAlignment.FaceSize, FaceAlignment.FaceSize);
                var embedding = _embedder.EmbedFace(crop);
                faces.Add(new FaceWithEmbedding(original, embedding));
            }

            return Task.FromResult<IReadOnlyList<FaceWithEmbedding>>(faces);
        }

        private static FaceDetection? ToOriginalSpace(FaceDetection face, LetterboxDecode letterbox)
        {
            var scale = letterbox.Scale;
            float ClampX(float v) => Math.Clamp(v / scale, 0, letterbox.OriginalWidth);
            float ClampY(float v) => Math.Clamp(v / scale, 0, letterbox.OriginalHeight);

            var x = ClampX(face.X);
            var y = ClampY(face.Y);
            var width = Math.Clamp(ClampX(face.X + face.Width) - x, 0, letterbox.OriginalWidth);
            var height = Math.Clamp(ClampY(face.Y + face.Height) - y, 0, letterbox.OriginalHeight);
            if (width < 2 || height < 2) return null;

            var landmarks = new float[face.Landmarks.Length];
            for (var i = 0; i < face.Landmarks.Length; i += 2)
            {
                landmarks[i] = ClampX(face.Landmarks[i]);
                landmarks[i + 1] = ClampY(face.Landmarks[i + 1]);
            }
            return new FaceDetection(x, y, width, height, face.Score, landmarks);
        }
    }
}
