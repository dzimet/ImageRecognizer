namespace PhotoAnalyzer.Models
{
    public sealed record MatchedFace(FaceDetection Face, float[] Embedding, PersonMatch? Match);
}
