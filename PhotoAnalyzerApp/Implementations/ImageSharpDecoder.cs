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
            path = ImageByteResolver.ResolveDecodePath(path);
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

        // CLIP-style preprocessing: scale so the short side reaches `size`, then take the
        // centered size x size window.
        public RgbImage LoadRgbCenterCrop(string path, int size)
        {
            path = ImageByteResolver.ResolveDecodePath(path);
            if (size <= 0) throw new ArgumentOutOfRangeException(nameof(size));

            using var image = Image.Load<Rgb24>(path);
            var scale = Math.Max((float)size / image.Width, (float)size / image.Height);
            var scaledWidth = Math.Max(size, (int)Math.Round(image.Width * scale));
            var scaledHeight = Math.Max(size, (int)Math.Round(image.Height * scale));

            using var resized = image.Clone(ctx => ctx.Resize(scaledWidth, scaledHeight, KnownResamplers.Bicubic));
            var left = (scaledWidth - size) / 2;
            var top = (scaledHeight - size) / 2;
            using var cropped = resized.Clone(ctx => ctx.Crop(new Rectangle(left, top, size, size)));

            return Extract(cropped, size, size);
        }

        public LetterboxDecode LoadRgbLetterbox(string path, int size)
        {
            path = ImageByteResolver.ResolveDecodePath(path);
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
