using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using PhotoAnalyzer;
using PhotoAnalyzer.Implementations;

public class XmpSidecarTests : IDisposable
{
    private readonly string _dir;

    public XmpSidecarTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "xmp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void PacketParsesAsXmlAndRoundtripsKeywords()
    {
        var packet = XmpSidecar.BuildPacket(new[] { "animal", "elephant", "thailand" }, "A caption.", "PhotoAnalyzer");
        var path = Path.Combine(_dir, "a.xmp");
        File.WriteAllText(path, packet);

        Assert.Equal(new[] { "animal", "elephant", "thailand" }, XmpSidecar.ReadKeywords(path));
    }

    [Fact]
    public void SpecialCharactersAreEscapedAndPreserved()
    {
        var packet = XmpSidecar.BuildPacket(new[] { "cats & dogs", "\"quoted\" <tag>" }, "He said \"hi\" & left <3", "PhotoAnalyzer");
        var path = Path.Combine(_dir, "b.xmp");
        File.WriteAllText(path, packet);

        Assert.Equal(new[] { "cats & dogs", "\"quoted\" <tag>" }, XmpSidecar.ReadKeywords(path));
        var doc = XDocument.Load(path);
        var description = doc.Descendants()
            .Single(e => e.Name.LocalName == "li" && (string?)e.Attribute(XNamespace.Xml + "lang") == "x-default");
        Assert.Equal("He said \"hi\" & left <3", description.Value);
    }

    [Fact]
    public void WriteIfChangedIsIdempotent()
    {
        var path = Path.Combine(_dir, "c.xmp");
        var packet = XmpSidecar.BuildPacket(new[] { "x" }, null, "PhotoAnalyzer");

        Assert.True(XmpSidecar.WriteIfChanged(path, packet));
        Assert.False(XmpSidecar.WriteIfChanged(path, packet));
        Assert.True(XmpSidecar.WriteIfChanged(path, XmpSidecar.BuildPacket(new[] { "y" }, null, "PhotoAnalyzer")));
    }

    [Fact]
    public void PathReplacesExtension()
    {
        Assert.Equal("/photos/a.xmp", XmpSidecar.PathFor("/photos/a.jpg"));
    }

    [Fact]
    public void EmptyKeywordsOmitSubjectBag()
    {
        var packet = XmpSidecar.BuildPacket(Array.Empty<string>(), "caption", "PhotoAnalyzer");

        Assert.DoesNotContain("dc:subject", packet);
        Assert.Contains("dc:description", packet);
    }

    [Fact]
    public void XmpFlagOnlyAppliesToAnalyze()
    {
        var ok = CommandLineOptions.Parse(new[] { "analyze", "/a", "--xmp" });
        Assert.Null(ok.Error);
        Assert.True(ok.Xmp);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "search", "--album", "/a", "--text", "t", "--xmp" }).Error);
    }
}
