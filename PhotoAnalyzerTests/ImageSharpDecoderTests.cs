using PhotoAnalyzer.Implementations;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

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

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}
