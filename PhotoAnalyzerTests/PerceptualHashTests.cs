using System;
using System.IO;
using PhotoAnalyzer;
using PhotoAnalyzer.Implementations;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

public class PerceptualHashTests
{
    private static Image<Rgb24> Gradient(int w = 256, int h = 192)
    {
        var img = new Image<Rgb24>(w, h);
        img.ProcessPixelRows(acc =>
        {
            for (var y = 0; y < acc.Height; y++)
            {
                var row = acc.GetRowSpan(y);
                for (var x = 0; x < row.Length; x++)
                    row[x] = new Rgb24((byte)x, (byte)y, (byte)((x + y) / 2));
            }
        });
        return img;
    }

    private static readonly Guid DirId = Guid.NewGuid();

    private static string TempPath(string name)
    {
        var dir = Path.Combine(Path.GetTempPath(), "dhash-" + DirId.ToString("N"));
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, name);
    }

    [Fact]
    public void IdenticalImagesHashIdentically()
    {
        using var a = Gradient();
        using var b = Gradient();

        Assert.Equal(PerceptualHash.DHash(a), PerceptualHash.DHash(b));
        Assert.Equal(0, PerceptualHash.Hamming(PerceptualHash.DHash(a), PerceptualHash.DHash(b)));
    }

    [Fact]
    public void ResizeAndRecompressStaysClose()
    {
        var path = TempPath("src.jpg");
        using (var img = Gradient())
            img.Save(path, new JpegEncoder { Quality = 90 });

        ulong original = PerceptualHash.DHashFile(path);

        using (var img = Image.Load<Rgb24>(path))
        using (var small = img.Clone(x => x.Resize(320, 240)))
            small.Save(path, new JpegEncoder { Quality = 50 });
        ulong resized = PerceptualHash.DHashFile(path);

        Assert.True(PerceptualHash.Hamming(original, resized) <= PerceptualHash.DefaultMaxDistance);
    }

    [Fact]
    public void DifferentImagesHashFarApart()
    {
        using var a = Gradient();
        using var b = new Image<Rgb24>(256, 192);
        b.ProcessPixelRows(acc =>
        {
            for (var y = 0; y < acc.Height; y++)
            {
                var row = acc.GetRowSpan(y);
                for (var x = 0; x < row.Length; x++)
                    row[x] = new Rgb24((byte)(255 - x), (byte)y, (byte)((255 - x + y) / 2));
            }
        });

        Assert.True(PerceptualHash.Hamming(PerceptualHash.DHash(a), PerceptualHash.DHash(b)) > 16);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(0, 1, 1)]
    [InlineData(0x0F0FUL, 0xF0F0UL, 16)]
    [InlineData(ulong.MaxValue, 0UL, 64)]
    public void HammingCountsDifferingBits(ulong a, ulong b, int expected)
    {
        Assert.Equal(expected, PerceptualHash.Hamming(a, b));
    }

    [Fact]
    public void GrouperMergesTransitivePairs()
    {
        var g = new DedupGrouper(5);
        g.Union(0, 1);
        g.Union(1, 2);
        g.Union(3, 4);

        var groups = g.Groups();

        Assert.Equal(2, groups.Count);
        Assert.Equal(new[] { 0, 1, 2 }, groups[0]);
        Assert.Equal(new[] { 3, 4 }, groups[1]);
    }

    [Fact]
    public void GrouperIgnoresSingletons()
    {
        var g = new DedupGrouper(3);
        g.Union(0, 1);

        var groups = g.Groups();

        Assert.Single(groups);
        Assert.Equal(new[] { 0, 1 }, groups[0]);
    }
}

public class DedupCommandLineTests
{
    [Fact]
    public void ParsesDedupWithThreshold()
    {
        var r = CommandLineOptions.Parse(new[] { "dedup", "--album", "/a", "--max-distance", "6" });

        Assert.Null(r.Error);
        Assert.Equal("dedup", r.Verb);
        Assert.Equal(6, r.MaxHashDistance);
    }

    [Fact]
    public void MaxDistanceOutOfRangeIsUsageError()
    {
        Assert.NotNull(CommandLineOptions.Parse(new[] { "dedup", "--album", "/a", "--max-distance", "65" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "dedup", "--album", "/a", "--max-distance", "-1" }).Error);
    }

    [Fact]
    public void MaxDistanceOutsideDedupIsUsageError()
    {
        Assert.NotNull(CommandLineOptions.Parse(new[] { "analyze", "/a", "--max-distance", "5" }).Error);
    }

    [Fact]
    public void DedupRequiresAlbum()
    {
        Assert.NotNull(CommandLineOptions.Parse(new[] { "dedup" }).Error);
    }
}
