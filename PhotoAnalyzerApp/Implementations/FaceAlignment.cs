using System;
using PhotoAnalyzer.Models;

namespace PhotoAnalyzer.Implementations
{
    public readonly struct AffineTransform
    {
        public readonly double A, B, Tx, C, D, Ty;

        public AffineTransform(double a, double b, double tx, double c, double d, double ty)
        {
            A = a; B = b; Tx = tx; C = c; D = d; Ty = ty;
        }

        public (double X, double Y) Apply(double x, double y)
            => (A * x + B * y + Tx, C * x + D * y + Ty);

        public AffineTransform Invert()
        {
            var det = A * D - B * C;
            if (Math.Abs(det) < 1e-12) throw new ArgumentException("Singular transform.");
            var ia = D / det;
            var ib = -B / det;
            var ic = -C / det;
            var id = A / det;
            return new AffineTransform(ia, ib, -(ia * Tx + ib * Ty), ic, id, -(ic * Tx + id * Ty));
        }
    }

    public static class FaceAlignment
    {
        public const int FaceSize = 112;

        // ArcFace 5-point reference template (112x112): left eye, right eye, nose,
        // mouth-left, mouth-right. Matches insightface's arcface_src.
        public static readonly float[] TemplatePoints =
        {
            38.2946f, 51.6963f,
            73.5318f, 51.5014f,
            56.0252f, 71.7366f,
            41.5493f, 92.3655f,
            70.7292f, 92.2041f,
        };

        // Least-squares similarity transform (rotation + uniform scale + translation)
        // mapping srcPoints (10 floats) onto dstPoints.
        public static AffineTransform EstimateSimilarityTransform(float[] srcPoints, float[] dstPoints)
        {
            if (srcPoints.Length != 10 || dstPoints.Length != 10)
                throw new ArgumentException("Expected 5 points (10 floats).");

            var srcMeanX = 0.0; var srcMeanY = 0.0;
            for (var i = 0; i < 5; i++)
            {
                srcMeanX += srcPoints[i * 2];
                srcMeanY += srcPoints[i * 2 + 1];
            }
            srcMeanX /= 5; srcMeanY /= 5;

            var dstMeanX = 0.0; var dstMeanY = 0.0;
            for (var i = 0; i < 5; i++)
            {
                dstMeanX += dstPoints[i * 2];
                dstMeanY += dstPoints[i * 2 + 1];
            }
            dstMeanX /= 5; dstMeanY /= 5;

            var covarianceA = 0.0; // sum(px*qx + py*qy)
            var covarianceB = 0.0; // sum(px*qy - py*qx)
            var srcVariance = 0.0;
            for (var i = 0; i < 5; i++)
            {
                var px = srcPoints[i * 2] - srcMeanX;
                var py = srcPoints[i * 2 + 1] - srcMeanY;
                var qx = dstPoints[i * 2] - dstMeanX;
                var qy = dstPoints[i * 2 + 1] - dstMeanY;
                covarianceA += px * qx + py * qy;
                covarianceB += px * qy - py * qx;
                srcVariance += px * px + py * py;
            }

            if (srcVariance < 1e-12)
                throw new ArgumentException("Degenerate landmark set.");

            var scale = Math.Sqrt(covarianceA * covarianceA + covarianceB * covarianceB) / srcVariance;
            var angle = Math.Atan2(covarianceB, covarianceA);
            var cos = Math.Cos(angle) * scale;
            var sin = Math.Sin(angle) * scale;

            return new AffineTransform(
                cos, -sin, dstMeanX - (cos * srcMeanX - sin * srcMeanY),
                sin, cos, dstMeanY - (sin * srcMeanX + cos * srcMeanY));
        }

        public static AffineTransform EstimateAlignment(float[] landmarks)
            => EstimateSimilarityTransform(landmarks, TemplatePoints);

        // Backward-mapped bilinear warp: for every destination pixel, sample the source
        // at the inverse-transformed position. Out-of-bounds samples are black.
        public static RgbImage WarpAffine(RgbImage source, AffineTransform forward, int targetWidth, int targetHeight)
        {
            var inverse = forward.Invert();
            var output = new byte[targetWidth * targetHeight * 3];
            var src = source.Rgb.Span;

            for (var y = 0; y < targetHeight; y++)
            {
                for (var x = 0; x < targetWidth; x++)
                {
                    var (sx, sy) = inverse.Apply(x, y);
                    SampleBilinear(src, source.Width, source.Height, sx, sy, output, (y * targetWidth + x) * 3);
                }
            }
            return new RgbImage(targetWidth, targetHeight, output);
        }

        private static void SampleBilinear(ReadOnlySpan<byte> src, int width, int height, double x, double y,
            byte[] output, int destIndex)
        {
            if (x < 0 || y < 0 || x > width - 1 || y > height - 1)
                return;

            var x0 = (int)Math.Floor(x);
            var y0 = (int)Math.Floor(y);
            var x1 = Math.Min(x0 + 1, width - 1);
            var y1 = Math.Min(y0 + 1, height - 1);
            var fx = x - x0;
            var fy = y - y0;

            var i00 = (y0 * width + x0) * 3;
            var i10 = (y0 * width + x1) * 3;
            var i01 = (y1 * width + x0) * 3;
            var i11 = (y1 * width + x1) * 3;

            for (var c = 0; c < 3; c++)
            {
                var top = src[i00 + c] * (1 - fx) + src[i10 + c] * fx;
                var bottom = src[i01 + c] * (1 - fx) + src[i11 + c] * fx;
                var value = top * (1 - fy) + bottom * fy;
                output[destIndex + c] = (byte)Math.Clamp(Math.Round(value), 0, 255);
            }
        }
    }
}
