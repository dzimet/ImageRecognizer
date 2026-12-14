using System;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhotoAnalyzer.Implementations
{
    public static class Sharpness
    {
        public const int AnalysisWidth = 512;
        public const double DefaultBlurThreshold = 120.0;

        public static double LaplacianVariance(Image<Rgb24> image)
        {
            using var gray = image.Clone(x =>
            {
                x.Grayscale(GrayscaleMode.Bt709);
                x.Resize(new ResizeOptions
                {
                    Mode = ResizeMode.Max,
                    Size = new Size(AnalysisWidth, AnalysisWidth),
                });
            });

            var w = gray.Width;
            var h = gray.Height;
            if (w < 3 || h < 3) return 0.0;

            var pixels = new float[w * h];
            gray.ProcessPixelRows(acc =>
            {
                for (var y = 0; y < acc.Height; y++)
                {
                    var row = acc.GetRowSpan(y);
                    for (var x = 0; x < row.Length; x++)
                        pixels[y * w + x] = row[x].R;
                }
            });

            var sum = 0.0;
            var sumSq = 0.0;
            var count = (w - 2) * (h - 2);
            for (var y = 1; y < h - 1; y++)
            {
                var up = (y - 1) * w;
                var mid = y * w;
                var down = (y + 1) * w;
                for (var x = 1; x < w - 1; x++)
                {
                    var lap = 4.0 * pixels[mid + x]
                        - pixels[up + x] - pixels[down + x]
                        - pixels[mid + x - 1] - pixels[mid + x + 1];
                    sum += lap;
                    sumSq += lap * lap;
                }
            }

            var mean = sum / count;
            return sumSq / count - mean * mean;
        }

        public static double ScoreFile(string path)
        {
            path = ImageByteResolver.ResolveDecodePath(path);
            using var image = Image.Load<Rgb24>(path);
            return LaplacianVariance(image);
        }
    }
}
