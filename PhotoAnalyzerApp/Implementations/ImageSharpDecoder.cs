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

            return Extract(image, width, height);
        }

        public LetterboxDecode LoadRgbLetterbox(string path, int size)
        {
            if (size <= 0) throw new ArgumentOutOfRangeException(nameof(size));

            using var image = Image.Load<Rgb24>(path);
            var originalWidth = image.Width;
            var originalHeight = image.Height;
            var scale = Math.Min((float)size / originalWidth, (float)size / originalHeight);
            var scaledWidth = Math.Max(1, (int)Math.Round(originalWidth * scale));
            var scaledHeight = Math.Max(1, (int)Math.Round(originalHeight * scale));

            using var resized = image.Clone(ctx => ctx.Resize(scaledWidth, scaledHeight));
            using var canvas = new Image<Rgb24>(size, size);
            canvas.Mutate(ctx => ctx.DrawImage(resized, Point.Empty, 1f));

            return new LetterboxDecode(Extract(canvas, size, size), scale, originalWidth, originalHeight);
        }

        private static RgbImage Extract(Image<Rgb24> image, int width, int height)
        {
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
