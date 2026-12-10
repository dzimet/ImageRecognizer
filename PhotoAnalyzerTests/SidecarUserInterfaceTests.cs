using PhotoAnalyzer.Implementations;

public class SidecarUserInterfaceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(),
        nameof(SidecarUserInterfaceTests) + "_" + Guid.NewGuid().ToString("N"));

    public SidecarUserInterfaceTests() => Directory.CreateDirectory(_dir);

    [Fact]
    public async Task WritesDescriptionBesideImage()
    {
        var imagePath = Path.Combine(_dir, "beach.jpg");

        await new SidecarUserInterface().ShowAsync(imagePath, "This photo shows beach (99%).");

        Assert.Equal("This photo shows beach (99%).",
            await File.ReadAllTextAsync(Path.Combine(_dir, "beach.txt")));
    }

    [Fact]
    public async Task OverwritesExistingSidecar()
    {
        var imagePath = Path.Combine(_dir, "beach.jpg");
        File.WriteAllText(Path.Combine(_dir, "beach.txt"), "stale");

        await new SidecarUserInterface().ShowAsync(imagePath, "fresh");

        Assert.Equal("fresh", await File.ReadAllTextAsync(Path.Combine(_dir, "beach.txt")));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}
