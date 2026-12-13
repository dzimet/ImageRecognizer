using System;
using System.Collections.Generic;
using System.Text.Json;
using PhotoAnalyzer.Models;

using PhotoAnalyzer;

namespace PhotoAnalyzer.Implementations
{
    // JSON encoding for the faces-stage cache value: detected boxes, scores, landmarks
    // and embeddings, so a cache hit can rebuild face rows and re-match against the
    // current templates without re-running SCRFD/ArcFace.
    public static class FaceStageCodec
    {
        public const string ParamsHash = "thr=0.5,nms=0.4";

        // Cosine-similarity threshold for matching a face against an enrolled template.
        public const double MatchThreshold = 0.45;

        internal sealed record Entry(float X, float Y, float W, float H, float Score, float[] Landmarks, float[] Embedding);

        public static string Encode(IReadOnlyList<(FaceDetection Face, float[] Embedding)> faces)
        {
            var entries = new List<Entry>(faces.Count);
            foreach (var (face, embedding) in faces)
                entries.Add(new Entry(face.X, face.Y, face.Width, face.Height, face.Score, face.Landmarks, embedding));
            return JsonSerializer.Serialize(entries, AppJsonContext.Default.ListEntry);
        }

        public static IReadOnlyList<(FaceDetection Face, float[] Embedding)> Decode(string json)
        {
            var entries = JsonSerializer.Deserialize(json, AppJsonContext.Default.ListEntry)
                ?? throw new InvalidDataException("Faces-stage cache value is not a JSON array.");
            var faces = new List<(FaceDetection, float[])>(entries.Count);
            foreach (var e in entries)
                faces.Add((new FaceDetection(e.X, e.Y, e.W, e.H, e.Score, e.Landmarks), e.Embedding));
            return faces;
        }
    }
}
