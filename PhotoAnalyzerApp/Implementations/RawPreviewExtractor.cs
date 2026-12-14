using System;
using System.Collections.Generic;
using System.IO;

namespace PhotoAnalyzer.Implementations
{
    // ADR-0002: TIFF-based RAW (CR2/NEF/ARW/DNG/RW2/ORF) carry a full-size JPEG
    // preview. We extract the largest embedded JPEG (via the standard IFD
    // JPEGInterchangeFormat/StripOffsets pointers plus a bounded marker scan) and
    // feed it to the normal pipeline instead of demosaicing. Never demosaic: the
    // models see <=512px, so an embedded preview is already above model resolution.
    public static class RawPreviewExtractor
    {
        private static readonly HashSet<string> RawExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".cr2", ".nef", ".arw", ".dng", ".rw2", ".orf"
        };

        private const int JpegInterchangeFormat = 0x0201;
        private const int JpegInterchangeFormatLength = 0x0202;
        private const int Compression = 0x0103;
        private const int StripOffsets = 0x0111;
        private const int StripByteCounts = 0x0117;
        private const long MaxFileBytes = 512L * 1024 * 1024;

        public static bool IsRaw(string path) => RawExtensions.Contains(Path.GetExtension(path));

        public static bool TryExtractJpeg(string path, out byte[]? jpeg, out string? error)
        {
            jpeg = null;
            error = null;
            if (!IsRaw(path))
            {
                error = $"{Path.GetExtension(path)} is not a RAW container";
                return false;
            }

            byte[] bytes;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) { error = "photo not found"; return false; }
                if (info.Length > MaxFileBytes) { error = "file too large for preview extraction"; return false; }
                bytes = File.ReadAllBytes(path);
            }
            catch (IOException ex)
            {
                error = ex.Message;
                return false;
            }

            if (bytes.Length < 8) { error = "file too small to be TIFF/RAW"; return false; }

            var candidates = new List<(int Offset, int Length)>();
            if (IsTiff(bytes, out bool littleEndian))
                CollectIfdCandidates(bytes, littleEndian, candidates);
            CollectMarkerJpegs(bytes, candidates);

            (int Offset, int Length) best = default;
            var found = false;
            foreach (var c in candidates)
            {
                if (!IsValidJpegRegion(bytes, c.Offset, c.Length)) continue;
                if (!found || c.Length > best.Length) { best = c; found = true; }
            }

            if (!found)
            {
                error = "no embedded JPEG preview found";
                return false;
            }

            var end = EndOfJpeg(bytes, best.Offset, best.Offset + best.Length);
            var len = end - best.Offset;
            jpeg = new byte[len];
            Array.Copy(bytes, best.Offset, jpeg, 0, len);
            return true;
        }

        private static bool IsTiff(byte[] b, out bool littleEndian)
        {
            if (b[0] == 'I' && b[1] == 'I') littleEndian = true;
            else if (b[0] == 'M' && b[1] == 'M') littleEndian = false;
            else { littleEndian = true; return false; }
            return ReadUShort(b, 2, littleEndian) == 42;
        }

        private static void CollectIfdCandidates(byte[] b, bool le, List<(int, int)> outList)
        {
            var visited = new HashSet<int>();
            var ifd = (long)ReadUInt(b, 4, le);
            for (var level = 0; level < 4 && ifd >= 8 && ifd < b.Length && visited.Add((int)ifd); level++)
            {
                var count = ReadUShort(b, (int)ifd, le);
                var pos = (int)ifd + 2;
                int? jpegs = null, jpegLen = null, compression = null;
                uint[]? stripOffsets = null, stripCounts = null;

                for (var e = 0; e < count && pos + 12 <= b.Length; e++, pos += 12)
                {
                    var tag = ReadUShort(b, pos, le);
                    var type = ReadUShort(b, pos + 2, le);
                    var n = ReadUInt(b, pos + 4, le);
                    switch (tag)
                    {
                        case JpegInterchangeFormat: jpegs = ReadTagUInt(b, pos, le, type, n); break;
                        case JpegInterchangeFormatLength: jpegLen = ReadTagUInt(b, pos, le, type, n); break;
                        case Compression: compression = ReadTagUInt(b, pos, le, type, n); break;
                        case StripOffsets: stripOffsets = ReadTagUIntArray(b, pos, le, type, n); break;
                        case StripByteCounts: stripCounts = ReadTagUIntArray(b, pos, le, type, n); break;
                    }
                }

                if (jpegs != null && jpegLen != null && jpegLen > 0)
                    outList.Add((jpegs.Value, jpegLen.Value));

                if (compression == 6 && stripOffsets != null && stripCounts != null &&
                    stripOffsets.Length == 1 && stripCounts.Length == 1)
                    outList.Add(((int)stripOffsets[0], (int)stripCounts[0]));

                var nextPos = pos;
                ifd = nextPos + 4 <= b.Length ? ReadUInt(b, nextPos, le) : 0;
            }
        }

        // Bounded scan for SOI..EOI spans; the standard way to locate the largest
        // preview in files whose MakerNote stores previews without a portable pointer.
        private static void CollectMarkerJpegs(byte[] b, List<(int, int)> outList)
        {
            for (var i = 0; i + 1 < b.Length; i++)
            {
                if (b[i] != 0xFF || b[i + 1] != 0xD8) continue;
                var end = ScanToEoi(b, i + 2);
                if (end < 0) { end = b.Length; }
                outList.Add((i, end - i));
                i = Math.Max(i + 1, end - 1);
            }
        }

        private static int ScanToEoi(byte[] b, int from)
        {
            for (var j = from; j + 1 < b.Length; j++)
                if (b[j] == 0xFF && b[j + 1] == 0xD9) return j + 2;
            return -1;
        }

        private static int EndOfJpeg(byte[] b, int start, int hardEnd)
        {
            var end = ScanToEoi(b, start + 2);
            return end > 0 && end <= hardEnd ? end : hardEnd;
        }

        private static bool IsValidJpegRegion(byte[] b, int offset, int length)
        {
            if (offset < 0 || length < 4) return false;
            if ((long)offset + length > b.Length) return false;
            if (b[offset] != 0xFF || b[offset + 1] != 0xD8) return false;
            // Require a closing EOI somewhere in the region to reject truncated or
            // false-positive spans before we commit to the largest candidate.
            for (var j = offset + 2; j + 1 < offset + length; j++)
                if (b[j] == 0xFF && b[j + 1] == 0xD9) return true;
            return false;
        }

        private static int? ReadTagUInt(byte[] b, int entryPos, bool le, ushort type, uint count)
        {
            var arr = ReadTagUIntArray(b, entryPos, le, type, count);
            return arr != null && arr.Length > 0 ? (int)arr[0] : (int?)null;
        }

        private static uint[]? ReadTagUIntArray(byte[] b, int entryPos, bool le, ushort type, uint count)
        {
            var size = TypeSize(type);
            if (size == 0 || count == 0 || count > 1024 * 1024) return null;
            var total = (long)count * size;

            int dataPos;
            if (total <= 4)
            {
                dataPos = entryPos + 8;
            }
            else
            {
                dataPos = (int)ReadUInt(b, entryPos + 8, le);
                if (dataPos < 0 || (long)dataPos + total > b.Length) return null;
            }

            var result = new uint[count];
            for (uint i = 0; i < count; i++)
            {
                var p = dataPos + (int)(i * size);
                result[i] = size switch
                {
                    1 => b[p],
                    2 => ReadUShort(b, p, le),
                    4 => ReadUInt(b, p, le),
                    _ => 0
                };
            }
            return result;
        }

        private static int TypeSize(ushort type) => type switch
        {
            1 or 2 or 6 or 7 => 1,
            3 or 8 => 2,
            4 or 9 or 11 => 4,
            5 or 10 or 12 => 8,
            _ => 0
        };

        private static ushort ReadUShort(byte[] b, int pos, bool le)
        {
            if (pos < 0 || pos + 2 > b.Length) return 0;
            return le
                ? (ushort)(b[pos] | (b[pos + 1] << 8))
                : (ushort)((b[pos] << 8) | b[pos + 1]);
        }

        private static uint ReadUInt(byte[] b, int pos, bool le)
        {
            if (pos < 0 || pos + 4 > b.Length) return 0;
            return le
                ? (uint)(b[pos] | (b[pos + 1] << 8) | (b[pos + 2] << 16) | (b[pos + 3] << 24))
                : (uint)((b[pos] << 24) | (b[pos + 1] << 16) | (b[pos + 2] << 8) | b[pos + 3]);
        }
    }
}
