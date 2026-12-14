using System.Runtime.InteropServices;
using PhotoAnalyzer.Implementations;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;

public class FFmpegBridgeTests : IDisposable
{
    private static readonly bool Posix = !RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

    private readonly string _dir;
    private readonly string _stubDir;
    private readonly string _fixture;
    private readonly string _countFile;
    private readonly string _originalPath;

    public FFmpegBridgeTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"ffmptest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);
        _stubDir = Path.Combine(_dir, "stub");
        Directory.CreateDirectory(_stubDir);
        _countFile = Path.Combine(_dir, "calls");

        _fixture = Path.Combine(_dir, "fixture.jpg");
        using (var img = new Image<Rgb24>(8, 8, new Rgb24(10, 20, 30)))
            img.Save(_fixture, new JpegEncoder());

        _originalPath = Environment.GetEnvironmentVariable("PATH") ?? "";
        FFmpegBridge.OverrideExecutableForTests(null); // cached miss: no ffmpeg anywhere
    }

    private void InstallStub(string body)
    {
        var script = Path.Combine(_stubDir, "ffmpeg");
        File.WriteAllText(script, "#!/bin/sh\n" + body + "\n");
        File.SetUnixFileMode(script,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
            UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
            UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        Environment.SetEnvironmentVariable("PATH", _stubDir + Path.PathSeparator + _originalPath);
        FFmpegBridge.OverrideExecutableForTests(null);
        // Re-arm the real probe against the modified PATH:
        ResetProbe();
    }

    private static void ResetProbe()
    {
        // OverrideExecutableForTests(null) caches a miss; force a fresh probe.
        var field = typeof(FFmpegBridge).GetField("_probed", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        field.SetValue(null, false);
    }

    private string Heic()
    {
        var p = Path.Combine(_dir, $"photo{Guid.NewGuid():N}.heic");
        File.WriteAllBytes(p, new byte[] { 0, 0, 0, 24, 102, 116, 121, 112 });
        return p;
    }

    [Fact]
    public void PlainFormatsPassThroughWithoutFfmpeg()
    {
        Assert.False(FFmpegBridge.IsBridgeable(_fixture));
        Assert.Equal(_fixture, FFmpegBridge.ResolveDecodePath(_fixture));
    }

    [Fact]
    public void HeicWithoutFfmpegThrowsActionableMessage()
    {
        var ex = Assert.Throws<NotSupportedException>(() => FFmpegBridge.ResolveDecodePath(Heic()));
        Assert.Contains("ffmpeg", ex.Message);
    }

    [Fact]
    public void EnumerationAdoptsBridgeableContainers()
    {
        foreach (var name in new[] { "a.heic", "b.heif", "c.avif", "d.jpg", "e.tif", "f.psd" })
            File.WriteAllText(Path.Combine(_dir, name), "x");
        var listed = new FilePhotoRepository().EnumerateImages(_dir).Select(Path.GetFileName).ToList();
        Assert.Contains("a.heic", listed);
        Assert.Contains("b.heif", listed);
        Assert.Contains("c.avif", listed);
        Assert.Contains("d.jpg", listed);
        Assert.DoesNotContain("e.tif", listed); // BigTIFF DoS, still excluded
        Assert.DoesNotContain("f.psd", listed);
    }

    [Fact]
    public void StubFfmpegTranscodesOnceAndResultDecodes()
    {
        if (!Posix) return;
        InstallStub("""
            echo called >> "$STUB_COUNT"
            out=""
            while [ $# -gt 0 ]; do [ "$1" = "-y" ] || out="$1"; shift; done
            cp "$FIXTURE_JPG" "$out"
            """);
        Environment.SetEnvironmentVariable("STUB_COUNT", _countFile);
        Environment.SetEnvironmentVariable("FIXTURE_JPG", _fixture);

        var heic = Heic();
        var jpeg = FFmpegBridge.ResolveDecodePath(heic);
        Assert.EndsWith(".jpg", jpeg);
        Assert.NotEqual(heic, jpeg);
        using (var img = Image.Load<Rgb24>(jpeg))
            Assert.Equal(8, img.Width);

        var again = FFmpegBridge.ResolveDecodePath(heic);
        Assert.Equal(jpeg, again);
        Assert.Equal(1, File.ReadAllLines(_countFile).Length);
    }

    [Fact]
    public void StubFfmpegFailureSurfacesExitCode()
    {
        if (!Posix) return;
        InstallStub("exit 1");
        var ex = Assert.Throws<NotSupportedException>(() => FFmpegBridge.ResolveDecodePath(Heic()));
        Assert.Contains("exit 1", ex.Message);
    }

    [Fact]
    public void ModifiedPhotoReTranscodes()
    {
        if (!Posix) return;
        InstallStub("""
            echo called >> "$STUB_COUNT"
            out=""
            while [ $# -gt 0 ]; do [ "$1" = "-y" ] || out="$1"; shift; done
            cp "$FIXTURE_JPG" "$out"
            """);
        Environment.SetEnvironmentVariable("STUB_COUNT", _countFile);
        Environment.SetEnvironmentVariable("FIXTURE_JPG", _fixture);

        var heic = Heic();
        FFmpegBridge.ResolveDecodePath(heic);
        File.SetLastWriteTimeUtc(heic, DateTime.UtcNow.AddSeconds(5));
        FFmpegBridge.ResolveDecodePath(heic);
        Assert.Equal(2, File.ReadAllLines(_countFile).Length);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PATH", _originalPath);
        FFmpegBridge.OverrideExecutableForTests(null);
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}
