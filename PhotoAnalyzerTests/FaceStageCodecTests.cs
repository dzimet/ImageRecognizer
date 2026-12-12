using PhotoAnalyzer.Implementations;
using PhotoAnalyzer.Models;

public class FaceStageCodecTests
{
    [Fact]
    public void Encode_ThenDecode_PreservesDetectionsAndEmbeddings()
    {
        var landmarks = new float[] { 1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f, 9f, 10f };
        var embedding = Enumerable.Range(0, 512).Select(i => (float)Math.Sin(i)).ToArray();
        var faces = new List<(FaceDetection, float[])>
        {
            (new FaceDetection(10.5f, 20.25f, 30f, 40f, 0.99f, landmarks), embedding),
            (new FaceDetection(0f, 0f, 1f, 1f, 0.5f, new float[10]), new float[512]),
        };

        var decoded = FaceStageCodec.Decode(FaceStageCodec.Encode(faces));

        Assert.Equal(2, decoded.Count);
        Assert.Equal(faces[0].Item1, decoded[0].Face, new FloatArrayFaceDetectionComparer());
        Assert.Equal(embedding, decoded[0].Embedding);
        Assert.Equal(faces[1].Item1, decoded[1].Face, new FloatArrayFaceDetectionComparer());
        Assert.Equal(new float[512], decoded[1].Embedding);
    }

    [Fact]
    public void Encode_EmptyList_RoundTripsToEmpty()
    {
        Assert.Empty(FaceStageCodec.Decode(FaceStageCodec.Encode(new List<(FaceDetection, float[])>())));
    }

    private sealed class FloatArrayFaceDetectionComparer : IEqualityComparer<FaceDetection>
    {
        public bool Equals(FaceDetection? a, FaceDetection? b) =>
            a != null && b != null &&
            a.X == b.X && a.Y == b.Y && a.Width == b.Width && a.Height == b.Height && a.Score == b.Score &&
            a.Landmarks.SequenceEqual(b.Landmarks);

        public int GetHashCode(FaceDetection obj) => 0;
    }
}
