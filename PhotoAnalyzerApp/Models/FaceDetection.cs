namespace PhotoAnalyzer.Models
{
    // Bounding box + 5-point landmarks (left eye, right eye, nose, mouth-left, mouth-right
    // as 10 floats) for one detected face.
    public sealed record FaceDetection(float X, float Y, float Width, float Height, float Score, float[] Landmarks);
}
