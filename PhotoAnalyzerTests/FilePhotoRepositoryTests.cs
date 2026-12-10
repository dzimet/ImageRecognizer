using PhotoAnalyzer.Implementations;

public class FilePhotoRepositoryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(),
        nameof(FilePhotoRepositoryTests) + "_" + Guid.NewGuid().ToString("N"));

    public FilePhotoRepositoryTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "sub"));
        File.WriteAllText(Path.Combine(_root, "a.jpg"), "");
        File.WriteAllText(Path.Combine(_root, "notes.txt"), "");
        File.WriteAllText(Path.Combine(_root, "sub", "b.jpeg"), "");
        File.WriteAllText(Path.Combine(_root, "sub", "c.PNG"), "");
        File.WriteAllText(Path.Combine(_root, "sub", "d.webp"), "");
        File.WriteAllText(Path.Combine(_root, "scan.tiff"), "");
    }

    [Fact]
    public void EnumeratesImagesRecursivelyIgnoringOtherFiles()
    {
        var images = new FilePhotoRepository().EnumerateImages(_root).ToList();

        Assert.Equal(4, images.Count);
        Assert.DoesNotContain(images, p => Path.GetExtension(p).Equals(".tiff", StringComparison.OrdinalIgnoreCase));
        Assert.All(images, p => Assert.Contains(Path.GetFileName(p), new[] { "a.jpg", "b.jpeg", "c.PNG", "d.webp" }));
    }

    [Fact]
    public void ThrowsWhenRootMissing()
    {
        Assert.Throws<DirectoryNotFoundException>(() =>
            new FilePhotoRepository().EnumerateImages(Path.Combine(_root, "nope")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ThrowsWhenRootMissingValue(string? root)
    {
        Assert.Throws<ArgumentException>(() => new FilePhotoRepository().EnumerateImages(root!));
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }
}
