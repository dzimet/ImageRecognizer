using System;
using System.Collections.Generic;
using System.Text;
using PhotoAnalyzer.Models;

namespace PhotoAnalyzer.Implementations
{
    public static class FaceSelection
    {
        // Maps a 1-based --face index to a position in the detected-face list
        // (ordered by detection score). Without an index, exactly one face is required.
        public static int ResolveIndex(int faceCount, int? oneBasedFace)
        {
            if (faceCount == 0) throw new InvalidOperationException("no faces detected");

            if (oneBasedFace == null)
            {
                if (faceCount > 1)
                    throw new InvalidOperationException($"{faceCount} faces detected (re-run with --face N to pick one)");
                return 0;
            }

            var index = oneBasedFace.Value - 1;
            if (index >= faceCount)
                throw new InvalidOperationException($"--face {oneBasedFace} is out of range (photo has {faceCount} face(s))");
            return index;
        }

        public static string DescribeFaces(IReadOnlyList<FaceWithEmbedding> faces)
        {
            var builder = new StringBuilder();
            for (var i = 0; i < faces.Count; i++)
            {
                var face = faces[i].Face;
                if (i > 0) builder.AppendLine();
                builder.Append($"    face {i + 1}: box=({face.X:F0},{face.Y:F0},{face.Width:F0}x{face.Height:F0}) score={face.Score:F2}");
            }
            return builder.ToString();
        }
    }
}
