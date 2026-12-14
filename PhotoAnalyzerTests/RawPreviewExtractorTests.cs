using PhotoAnalyzer.Implementations;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;

public class RawPreviewExtractorTests : IDisposable
{
    private readonly string _dir;

    public RawPreviewExtractorTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"rawtest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);
    }

    private byte[] Jpeg(int size)
    {
        using var img = new Image<Rgb24>(size, size, new Rgb24(20, 40, 60));
        using var ms = new MemoryStream();
        img.Save(ms, new JpegEncoder());
        return ms.ToArray();
    }

    private string Write(string name, byte[] bytes)
    {
        var p = Path.Combine(_dir, name);
        File.WriteAllBytes(p, bytes);
        return p;
    }

    // Builds a spec-correct TIFF: header + IFD0 (+ optional preview tags) +
    // optional IFD1 holding JPEGInterchangeFormat/Length, with the JPEG bytes
    // placed at the end. Faithful to how cameras store the preview pointer.
    private static byte[] BuildTiff(bool le, byte[]? preview, bool previewInIfd1 = true,
                                    bool stripMode = false)
    {
        var ms = new MemoryStream();
        void U16(ushort v) { if (le) { ms.WriteByte((byte)v); ms.WriteByte((byte)(v >> 8)); } else { ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)v); } }
        void U32(uint v) { if (le) { for (int i = 0; i < 4; i++) ms.WriteByte((byte)(v >> (8 * i))); } else { for (int i = 3; i >= 0; i--) ms.WriteByte((byte)(v >> (8 * i))); } }
        void Entry(ushort tag, ushort type, uint count, uint value) { U16(tag); U16(type); U32(count); U32(value); }

        U16(le ? (ushort)0x4949 : (ushort)0x4D4D); // II / MM
        U16(42);
        U32(8); // (placeholder header; rewritten below)
        ms.SetLength(0);

        int ifd1EntryCount = previewInIfd1 && preview != null && !stripMode ? 2 : 0;
        int ifd0EntryCount = 1 + (stripMode && preview != null ? 3 : 0) + (!previewInIfd1 && preview != null ? 2 : 0);

        long ifd0At = 8;
        long ifd1At = 8 + (2 + ifd0EntryCount * 12 + 4);
        long previewAt = ifd1At + (ifd1EntryCount > 0 ? 2 + ifd1EntryCount * 12 + 4 : 0);

        // header
        U16(le ? (ushort)0x4949 : (ushort)0x4D4D);
        U16(42);
        U32((uint)ifd0At);

        // IFD0
        U16((ushort)ifd0EntryCount);
        Entry(0x0100, 3, 1, 8); // ImageWidth SHORT = 8 (inline)
        if (!previewInIfd1 && preview != null)
        {
            Entry(0x0201, 4, 1, (uint)previewAt);
            Entry(0x0202, 4, 1, (uint)preview!.Length);
        }
        if (stripMode && preview != null)
        {
            Entry(0x0103, 3, 1, 6); // Compression = JPEG
            Entry(0x0111, 4, 1, (uint)previewAt); // StripOffsets
            Entry(0x0117, 4, 1, (uint)preview!.Length); // StripByteCounts
        }
        U32(ifd1EntryCount > 0 ? (uint)ifd1At : 0u);

        // IFD1
        if (ifd1EntryCount > 0)
        {
            U16((ushort)ifd1EntryCount);
            Entry(0x0201, 4, 1, (uint)previewAt);
            Entry(0x0202, 4, 1, (uint)preview!.Length);
            U32(0);
        }

        if (preview != null)
            ms.Write(preview, 0, preview.Length);

        return ms.ToArray();
    }

    [Fact]
    public void IsRawOnlyForRawExtensions()
    {
        foreach (var e in new[] { ".cr2", ".nef", ".arw", ".dng", ".rw2", ".orf" })
            Assert.True(RawPreviewExtractor.IsRaw("x" + e), e);
        foreach (var e in new[] { ".tif", ".tiff", ".jpg", ".heic", ".nef.x" })
            Assert.False(RawPreviewExtractor.IsRaw("x" + e), e);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExtractsPreviewViaIfd1(bool littleEndian)
    {
        var jpeg = Jpeg(16);
        var path = Write("a.dng", BuildTiff(littleEndian, jpeg, previewInIfd1: true));
        Assert.True(RawPreviewExtractor.TryExtractJpeg(path, out var outBytes, out var err), err);
        using var img = Image.Load<Rgb24>(outBytes!);
        Assert.Equal(16, img.Width);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExtractsPreviewViaIfd0(bool littleEndian)
    {
        var jpeg = Jpeg(12);
        var path = Write("b.dng", BuildTiff(littleEndian, jpeg, previewInIfd1: false));
        Assert.True(RawPreviewExtractor.TryExtractJpeg(path, out var outBytes, out var err), err);
        using var img = Image.Load<Rgb24>(outBytes!);
        Assert.Equal(12, img.Width);
    }

    [Fact]
    public void ExtractsSingleStripJpeg()
    {
        var jpeg = Jpeg(10);
        var path = Write("c.nef", BuildTiff(true, jpeg, stripMode: true));
        Assert.True(RawPreviewExtractor.TryExtractJpeg(path, out var outBytes, out var err), err);
        using var img = Image.Load<Rgb24>(outBytes!);
        Assert.Equal(10, img.Width);
    }

    [Fact]
    public void PicksLargestEmbeddedJpeg()
    {
        var small = Jpeg(8);
        var large = Jpeg(48);
        using var ms = new MemoryStream();
        ms.Write(new byte[] { (byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0 }, 0, 8); // tiny fake header (IFD0 empty-ish)
        // no valid IFD pointer to JPEG; rely on marker scan
        ms.Write(small, 0, small.Length);
        ms.Write(new byte[] { 0x00, 0x00 });
        ms.Write(large, 0, large.Length);
        var path = Write("d.cr2", ms.ToArray());
        Assert.True(RawPreviewExtractor.TryExtractJpeg(path, out var outBytes, out _));
        using var img = Image.Load<Rgb24>(outBytes!);
        Assert.Equal(48, img.Width);
    }

    [Fact]
    public void PreviewlessRawFailsWithActionableError()
    {
        var path = Write("e.arw", BuildTiff(true, null, previewInIfd1: false));
        Assert.False(RawPreviewExtractor.TryExtractJpeg(path, out var outBytes, out var err));
        Assert.Null(outBytes);
        Assert.Contains("preview", err!);
    }

    [Fact]
    public void NotTiffAndNoMarkersFails()
    {
        var bytes = new byte[64];
        for (var i = 0; i < bytes.Length; i++) bytes[i] = 0x11;
        var path = Write("f.dng", bytes);
        Assert.False(RawPreviewExtractor.TryExtractJpeg(path, out _, out _));
    }

    [Fact]
    public void OutOfBoundsDeclaredLengthIsSafe()
    {
        var jpeg = Jpeg(16);
        var bytes = BuildTiff(true, jpeg, previewInIfd1: true);
        // Corrupt the IFD1 length to overflow the file; the IFD candidate must be
        // rejected by bounds, but the marker scan still recovers the real preview.
        // Find the length entry (tag 0x0202) and rewrite its value to a huge number.
        int pos = 8;
        var ifd0Entries = BitConverter.ToUInt16(bytes, pos);
        pos += 2 + ifd0Entries * 12;
        uint ifd1At = BitConverter.ToUInt32(bytes, pos + 4 - 4); // nextIFD after entries... recompute:
        ifd1At = BitConverter.ToUInt32(bytes, 8 + 2 + ifd0Entries * 12);
        int ifd1Pos = (int)ifd1At;
        int ifd1Entries = BitConverter.ToUInt16(bytes, ifd1Pos);
        for (int e = 0; e < ifd1Entries; e++)
        {
            int entry = ifd1Pos + 2 + e * 12;
            if (BitConverter.ToUInt16(bytes, entry) == 0x0202)
                BitConverter.GetBytes(uint.MaxValue).CopyTo(bytes, entry + 8);
        }
        var path = Write("g.dng", bytes);
        Assert.True(RawPreviewExtractor.TryExtractJpeg(path, out var outBytes, out _));
        using var img = Image.Load<Rgb24>(outBytes!);
        Assert.Equal(16, img.Width);
    }

    [Fact]
    public void NonRawExtensionRejected()
    {
        Assert.False(RawPreviewExtractor.TryExtractJpeg(Write("h.jpg", Jpeg(8)), out _, out var err));
        Assert.Contains("not a RAW", err!);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}

public class ImageByteResolverTests : IDisposable
{
    private readonly string _dir;

    public ImageByteResolverTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"ibrtest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);
    }

    private byte[] Jpeg(int size)
    {
        using var img = new Image<Rgb24>(size, size, new Rgb24(1, 2, 3));
        using var ms = new MemoryStream();
        img.Save(ms, new JpegEncoder());
        return ms.ToArray();
    }

    [Fact]
    public void PlainFormatsPassThrough()
    {
        var jpg = Path.Combine(_dir, "a.jpg");
        File.WriteAllBytes(jpg, Jpeg(8));
        Assert.Equal(jpg, ImageByteResolver.ResolveDecodePath(jpg));
    }

    [Fact]
    public void RawRoutedToExtractedJpeg()
    {
        var raw = Path.Combine(_dir, "b.dng");
        File.WriteAllBytes(raw, BuildMinimalRawWithPreview(Jpeg(20)));
        var decoded = ImageByteResolver.ResolveDecodePath(raw);
        Assert.EndsWith(".jpg", decoded);
        Assert.NotEqual(raw, decoded);
        using var img = Image.Load<Rgb24>(decoded);
        Assert.Equal(20, img.Width);
    }

    [Fact]
    public void PreviewlessRawThrowsActionable()
    {
        var raw = Path.Combine(_dir, "c.nef");
        File.WriteAllBytes(raw, new byte[] { (byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0 });
        var ex = Assert.Throws<NotSupportedException>(() => ImageByteResolver.ResolveDecodePath(raw));
        Assert.Contains("preview", ex.Message);
    }

    private static byte[] BuildMinimalRawWithPreview(byte[] jpeg)
    {
        // IFD0 (1 entry) -> IFD1 (preview tags) -> jpeg
        var ms = new MemoryStream();
        void U16(ushort v) { ms.WriteByte((byte)v); ms.WriteByte((byte)(v >> 8)); }
        void U32(uint v) { for (int i = 0; i < 4; i++) ms.WriteByte((byte)(v >> (8 * i))); }
        void Entry(ushort tag, ushort type, uint count, uint value) { U16(tag); U16(type); U32(count); U32(value); }
        long ifd1At = 8 + (2 + 1 * 12 + 4);
        long previewAt = ifd1At + (2 + 2 * 12 + 4);
        U16(0x4949); U16(42); U32(8);
        U16(1); Entry(0x0100, 3, 1, 8); U32((uint)ifd1At);
        U16(2); Entry(0x0201, 4, 1, (uint)previewAt); Entry(0x0202, 4, 1, (uint)jpeg.Length); U32(0);
        ms.Write(jpeg, 0, jpeg.Length);
        return ms.ToArray();
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}
