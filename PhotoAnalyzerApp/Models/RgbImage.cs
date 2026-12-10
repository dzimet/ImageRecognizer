using System;

namespace PhotoAnalyzer.Models
{
    public readonly record struct RgbImage(int Width, int Height, ReadOnlyMemory<byte> Rgb);
}
