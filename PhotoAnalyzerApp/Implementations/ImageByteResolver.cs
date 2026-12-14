using System;
using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace PhotoAnalyzer.Implementations
{
    // Single entry point for "give me a path ImageSharp can decode for this
    // photo". Plain formats pass through; HEIC/AVIF go through the ffmpeg
    // bridge; TIFF-based RAW get their embedded JPEG preview extracted.
    public static class ImageByteResolver
    {
        private static readonly ConcurrentDictionary<string, string> RawPreviews = new();

        public static string ResolveDecodePath(string path)
        {
            if (RawPreviewExtractor.IsRaw(path)) return ResolveRawPreview(path);
            return FFmpegBridge.ResolveDecodePath(path);
        }

        private static string ResolveRawPreview(string path)
        {
            var info = new FileInfo(path);
            if (!info.Exists) throw new FileNotFoundException("Photo not found", path);
            var key = $"{path}|{info.LastWriteTimeUtc.Ticks}|{info.Length}";
            return RawPreviews.GetOrAdd(key, _ =>
            {
                if (!RawPreviewExtractor.TryExtractJpeg(path, out var jpeg, out var error) || jpeg == null)
                    throw new NotSupportedException(
                        $"{Path.GetExtension(path)} {error ?? "could not be decoded"}");

                var dir = Path.Combine(Path.GetTempPath(), "photoanalyzer-decode");
                Directory.CreateDirectory(dir);
                var hash = Convert.ToHexString(SHA1.HashData(
                    Encoding.UTF8.GetBytes($"{path}|{info.LastWriteTimeUtc.Ticks}"))).ToLowerInvariant();
                var final = Path.Combine(dir, $"{hash}.jpg");
                if (File.Exists(final) && new FileInfo(final).Length > 0) return final;

                var part = Path.Combine(dir, $"{hash}.{Environment.ProcessId}.jpg");
                try
                {
                    File.WriteAllBytes(part, jpeg);
                    File.Move(part, final, overwrite: true);
                }
                finally
                {
                    try { if (File.Exists(part)) File.Delete(part); } catch (IOException) { }
                }
                return final;
            });
        }
    }
}
