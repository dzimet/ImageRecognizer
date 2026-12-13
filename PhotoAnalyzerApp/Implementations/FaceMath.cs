using System;

namespace PhotoAnalyzer.Implementations
{
    public static class FaceMath
    {
        public static double CosineSimilarity(float[] a, float[] b)
        {
            if (a.Length != b.Length)
                throw new ArgumentException($"Vector length mismatch: {a.Length} vs {b.Length}.");

            double dot = 0, normA = 0, normB = 0;
            for (var i = 0; i < a.Length; i++)
            {
                dot += a[i] * b[i];
                normA += a[i] * a[i];
                normB += b[i] * b[i];
            }
            if (normA < 1e-12 || normB < 1e-12) return 0;
            return dot / Math.Sqrt(normA * normB);
        }

        public static byte[] BytesFromFloats(float[] vector)
        {
            var bytes = new byte[vector.Length * 4];
            Buffer.BlockCopy(vector, 0, bytes, 0, bytes.Length);
            return bytes;
        }

        public static float[] FloatsFromBytes(byte[] bytes)
        {
            var floats = new float[bytes.Length / 4];
            Buffer.BlockCopy(bytes, 0, floats, 0, bytes.Length);
            return floats;
        }

        public static float[] L2Normalize(float[] vector)
        {
            double norm = 0;
            for (var i = 0; i < vector.Length; i++) norm += vector[i] * vector[i];
            norm = Math.Sqrt(norm);
            if (norm < 1e-12) return (float[])vector.Clone();

            var result = new float[vector.Length];
            for (var i = 0; i < vector.Length; i++) result[i] = (float)(vector[i] / norm);
            return result;
        }
    }
}
