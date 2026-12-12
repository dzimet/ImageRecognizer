using PhotoAnalyzer.Implementations;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

public class ImageSharpDecoderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(),
        nameof(ImageSharpDecoderTests) + "_" + Guid.NewGuid().ToString("N"));

    public ImageSharpDecoderTests() => Directory.CreateDirectory(_dir);

    private string MakeSolidPng(string name, int size, Rgb24 rgb)
    {
        var path = Path.Combine(_dir, name);
        using var image = new Image<Rgb24>(size, size, rgb);
        image.SaveAsPng(path);
        return path;
    }

    [Fact]
    public void DecodesAndResizesToRgbBuffer()
    {
        var path = MakeSolidPng("red.png", 16, new Rgb24(255, 0, 0));

        var result = new ImageSharpDecoder().LoadRgb(path, 4, 3);

        Assert.Equal(4, result.Width);
        Assert.Equal(3, result.Height);
        Assert.Equal(4 * 3 * 3, result.Rgb.Length);
        Assert.All(result.Rgb.ToArray().Chunk(3), px =>
            Assert.Equal(new byte[] { 255, 0, 0 }, px));
    }

    [Fact]
    public void ThrowsOnNonImageFile()
    {
        var path = Path.Combine(_dir, "fake.png");
        File.WriteAllText(path, "not an image");

        Assert.ThrowsAny<Exception>(() => new ImageSharpDecoder().LoadRgb(path, 4, 4));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ThrowsOnInvalidDimensions(int size)
    {
        var path = MakeSolidPng("red.png", 8, new Rgb24(255, 0, 0));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ImageSharpDecoder().LoadRgb(path, size, 4));
    }

    [Fact]
    public void LoadRgbCenterCrop_TakesCenteredWindow()
    {
        // 64x32 image, white center columns (x 4..60) across full height, black side strips.
        var path = Path.Combine(_dir, "framed.png");
        using (var image = new Image<Rgb24>(64, 32, new Rgb24(0, 0, 0)))
        {
            for (var y = 0; y < 32; y++)
                for (var x = 4; x < 60; x++)
                    image[x, y] = new Rgb24(255, 255, 255);
            image.SaveAsPng(path);
        }

        // Short side (32) → 16 gives 32x16; centered 16x16 window maps to original x∈[16,48),
        // comfortably inside the white region (bicubic kernel would ring at hard edges).
        var result = new ImageSharpDecoder().LoadRgbCenterCrop(path, 16);

        Assert.Equal(16, result.Width);
        Assert.Equal(16, result.Height);
        Assert.All(result.Rgb.ToArray().Chunk(3), px =>
            Assert.Equal(new byte[] { 255, 255, 255 }, px));

        // A stretched load would have included the black side columns.
        var stretched = new ImageSharpDecoder().LoadRgb(path, 16, 16);
        Assert.Contains(stretched.Rgb.ToArray().Chunk(3), px => px[0] < 128);
    }

    [Fact]
    public void LoadRgbCenterCrop_UpscalesSmallImages()
    {
        var path = MakeSolidPng("red.png", 8, new Rgb24(255, 0, 0));

        var result = new ImageSharpDecoder().LoadRgbCenterCrop(path, 16);

        Assert.Equal(16, result.Width);
        Assert.Equal(16, result.Height);
        Assert.All(result.Rgb.ToArray().Chunk(3), px =>
            Assert.InRange(px[0], 250, 255));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}
