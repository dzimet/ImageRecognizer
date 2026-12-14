using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PhotoAnalyzer.Interfaces;

namespace PhotoAnalyzer.Implementations
{
    public class FilePhotoRepository : IPhotoRepository
    {
        private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            // .tif/.tiff intentionally excluded: ImageSharp 3.1.x has an unpatched BigTIFF DoS (GHSA-wmxv-xphr-5c9g).
            ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp",
            // .heic/.heif/.avif require ffmpeg on PATH (ADR-0002 bridge); without it they log-and-skip.
            ".heic", ".heif", ".avif"
        };

        public IEnumerable<string> EnumerateImages(string rootDirectory)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory))
                throw new ArgumentException("Root directory must be provided.", nameof(rootDirectory));
            if (!Directory.Exists(rootDirectory))
                throw new DirectoryNotFoundException($"Photo directory not found: {rootDirectory}");

            return Directory.EnumerateFiles(rootDirectory, "*", SearchOption.AllDirectories)
                .Where(p => SupportedExtensions.Contains(Path.GetExtension(p)))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }
}
