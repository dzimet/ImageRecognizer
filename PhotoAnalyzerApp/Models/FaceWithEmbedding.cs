namespace PhotoAnalyzer.Models
{
    // A detected face (coordinates in the space of the source LetterboxDecode) with its
    // L2-normalized identity embedding.
    public sealed record FaceWithEmbedding(FaceDetection Face, float[] Embedding);
}
