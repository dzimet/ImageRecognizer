using PhotoAnalyzer;

public class CommandLineOptionsTests
{
    [Fact]
    public void ParsesDirectoryOnly()
    {
        var result = CommandLineOptions.Parse(new[] { "/photos" });

        Assert.Null(result.Error);
        Assert.Equal("/photos", result.AlbumDirectory);
        Assert.False(result.WriteSidecars);
    }

    [Fact]
    public void ParsesSidecarsFlagInAnyOrder()
    {
        Assert.True(CommandLineOptions.Parse(new[] { "/photos", "--sidecars" }).WriteSidecars);
        Assert.True(CommandLineOptions.Parse(new[] { "--sidecars", "/photos" }).WriteSidecars);
    }

    [Fact]
    public void ParsesHelp()
    {
        Assert.True(CommandLineOptions.Parse(new[] { "--help" }).ShowHelp);
        Assert.True(CommandLineOptions.Parse(new[] { "-h" }).ShowHelp);
        Assert.Null(CommandLineOptions.Parse(new[] { "--help" }).Error);
    }

    [Fact]
    public void EmptyArgsIsAnError()
    {
        Assert.NotNull(CommandLineOptions.Parse(Array.Empty<string>()).Error);
    }

    [Fact]
    public void UnknownOptionIsAnError()
    {
        var result = CommandLineOptions.Parse(new[] { "/photos", "--frobnicate" });

        Assert.NotNull(result.Error);
        Assert.Contains("--frobnicate", result.Error);
    }

    [Fact]
    public void TwoDirectoriesIsAnError()
    {
        Assert.NotNull(CommandLineOptions.Parse(new[] { "/photos", "/more-photos" }).Error);
    }
}
