using System;
using System.Runtime.InteropServices;
using PhotoAnalyzer.Interfaces;
using PhotoAnalyzer.Models;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhotoAnalyzer.Implementations
{
    public class ImageSharpDecoder : IImageDecoder
    {
        public RgbImage LoadRgb(string path, int width, int height)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));

            using var image = Image.Load<Rgb24>(path);
            image.Mutate(ctx => ctx.Resize(new ResizeOptions
            {
                Size = new Size(width, height),
                Mode = ResizeMode.Stretch
            }));

            var bytes = new byte[width * height * 3];
            var destination = MemoryMarshal.AsBytes(bytes.AsSpan());
            for (var y = 0; y < height; y++)
            {
                var row = image.Frames.RootFrame.DangerousGetPixelRowMemory(y);
                MemoryMarshal.AsBytes(row.Span).CopyTo(destination[(y * width * 3)..]);
            }
            return new RgbImage(width, height, bytes);
        }
    }
}
