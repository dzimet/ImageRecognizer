namespace PhotoAnalyzer.Models
{
    // An image resized with preserved aspect ratio and zero-padded to size x size.
    // Original pixels map into this space by multiplying by Scale.
    public sealed record LetterboxDecode(RgbImage Image, float Scale, int OriginalWidth, int OriginalHeight);
}
