using System;
using System.Collections.Generic;
using System.IO;
using PhotoAnalyzer;
using PhotoAnalyzer.Implementations;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

public class ExifMetadataTests : IDisposable
{
    private readonly string _dir;

    public ExifMetadataTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "exif-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private string WriteJpeg(string name, string? when, double? lat, double? lon, string? make, string? model)
    {
        var path = Path.Combine(_dir, name);
        using var img = new Image<Rgb24>(64, 48);
        img.Mutate(x => x.BackgroundColor(Color.DarkSlateGray));
        if (when != null || lat != null || make != null)
        {
            var p = new ExifProfile();
            if (when != null) p.SetValue(ExifTag.DateTimeOriginal, when);
            if (make != null) p.SetValue(ExifTag.Make, make);
            if (model != null) p.SetValue(ExifTag.Model, model);
            if (lat != null && lon != null)
            {
                static Rational[] ToRat(double v)
                {
                    v = Math.Abs(v);
                    int d = (int)v;
                    double rem = (v - d) * 60;
                    int m = (int)rem;
                    double s = (rem - m) * 100;
                    return new[] { new Rational((uint)d, 1), new Rational((uint)m, 1), new Rational((uint)s, 100) };
                }
                p.SetValue(ExifTag.GPSLatitude, ToRat(lat.Value));
                p.SetValue(ExifTag.GPSLatitudeRef, lat.Value >= 0 ? "N" : "S");
                p.SetValue(ExifTag.GPSLongitude, ToRat(lon.Value));
                p.SetValue(ExifTag.GPSLongitudeRef, lon.Value >= 0 ? "E" : "W");
            }
            img.Metadata.ExifProfile = p;
        }
        img.Save(path, new JpegEncoder { Quality = 85 });
        return path;
    }

    [Fact]
    public void ReadsDateCameraAndGpsFromJpeg()
    {
        var path = WriteJpeg("a.jpg", "2019:06:12 15:04:05", 38.7223, -9.1393, "Canon", "EOS R5");

        var exif = ExifReader.Read(path);

        Assert.NotNull(exif);
        Assert.Equal(new DateTime(2019, 06, 12, 15, 04, 05), exif!.TakenAt);
        Assert.Equal("Canon", exif.CameraMake);
        Assert.Equal("EOS R5", exif.CameraModel);
        Assert.NotNull(exif.Latitude);
        Assert.NotNull(exif.Longitude);
        Assert.InRange(exif.Latitude!.Value, 38.71, 38.73);
        Assert.InRange(exif.Longitude!.Value, -9.15, -9.13);
    }

    [Fact]
    public void MissingExifReturnsNull()
    {
        var path = WriteJpeg("plain.jpg", null, null, null, null, null);

        Assert.Null(ExifReader.Read(path));
    }

    [Fact]
    public void ExifWithoutGpsStillYieldsDateAndCamera()
    {
        var path = WriteJpeg("nogps.jpg", "2021-12-25 08:30:00", null, null, null, "ILCE-7M3");

        var exif = ExifReader.Read(path);

        Assert.NotNull(exif);
        Assert.Equal(new DateTime(2021, 12, 25, 8, 30, 0), exif!.TakenAt);
        Assert.Null(exif.CameraMake);
        Assert.Equal("ILCE-7M3", exif.CameraModel);
        Assert.Null(exif.Latitude);
        Assert.Null(exif.Longitude);
    }

    [Theory]
    [InlineData("2019:06:12 15:04:05", true)]
    [InlineData("2019-06-12", true)]
    [InlineData("not a date", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ParsesExifDateTimeFormats(string? value, bool expected)
    {
        Assert.Equal(expected, ExifReader.TryParseExifDateTime(value, out _));
    }

    [Fact]
    public void GazetteerReverseGeocodesNearbyCityOnly()
    {
        Assert.Equal("Lisbon, Portugal", GeoPlace.Reverse(38.73, -9.15));
        Assert.Null(GeoPlace.Reverse(0, 0));
    }

    [Fact]
    public void GazetteerResolvesCaseInsensitiveAndRejectsUnknown()
    {
        Assert.NotNull(GeoPlace.Resolve("lisbon"));
        Assert.NotNull(GeoPlace.Resolve("Lisbon, Portugal"));
        Assert.Null(GeoPlace.Resolve("Atlantis"));
    }

    [Fact]
    public void GazetteerWithinUsesRadius()
    {
        var lisbon = GeoPlace.Resolve("Lisbon")!;
        Assert.True(GeoPlace.Within(38.75, -9.10, lisbon));
        Assert.False(GeoPlace.Within(40.41, -3.70, lisbon));
    }

    [Fact]
    public void MetadataStoreRoundtripsAndFilters()
    {
        var dbPath = Path.Combine(_dir, "meta.db");
        using var store = new SqlitePhotoMetadata(dbPath);
        var t = DateTime.UtcNow;
        store.Upsert("/a.jpg", new PhotoExif(new DateTime(2019, 1, 1), 38.72, -9.14, "Canon", "R5"), t, 10, 400.0);
        store.Upsert("/b.jpg", new PhotoExif(new DateTime(2022, 6, 1), 40.41, -3.70, null, null), t, 20);
        store.Upsert("/c.jpg", null, t, 30, 200.0);

        Assert.True(store.IsCurrent("/a.jpg", t, 10));
        Assert.False(store.IsCurrent("/a.jpg", t, 11));
        Assert.Equal(3, store.Count());
        Assert.Equal(new[] { "/b.jpg" }, store.Filter(new DateTime(2021, 1, 1), null, null).Select(r => r.PhotoPath));
        Assert.Equal(new[] { "/a.jpg" }, store.Filter(null, new DateTime(2021, 1, 1), null).Select(r => r.PhotoPath));
        var lisbon = GeoPlace.Resolve("Lisbon")!;
        Assert.Equal(new[] { "/a.jpg" }, store.Filter(null, null, lisbon).Select(r => r.PhotoPath));

        store.Upsert("/d.jpg", null, t, 40);
        Assert.False(store.IsCurrent("/d.jpg", t, 40));

        Assert.Equal(1, store.Prune(new[] { "/a.jpg", "/b.jpg", "/d.jpg" }));
        Assert.Equal(3, store.Count());
    }

    [Fact]
    public void ParsesDateAndPlaceSearchFilters()
    {
        var r = CommandLineOptions.Parse(new[] { "search", "--album", "/a", "--after", "2020-01-01", "--before", "2020-12-31", "--place", "Lisbon" });

        Assert.Null(r.Error);
        Assert.Equal(new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc), r.AfterUtc);
        Assert.Equal(new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddTicks(-1), r.BeforeUtc);
        Assert.Equal("Lisbon", r.Place);
    }

    [Fact]
    public void MetadataOnlySearchIsValid()
    {
        var r = CommandLineOptions.Parse(new[] { "search", "--album", "/a", "--place", "Lisbon" });

        Assert.Null(r.Error);
        Assert.Null(r.Person);
        Assert.Null(r.Text);
    }

    [Fact]
    public void InvalidDateFilterIsUsageError()
    {
        var r = CommandLineOptions.Parse(new[] { "search", "--album", "/a", "--after", "01/02/2020" });

        Assert.NotNull(r.Error);
    }

    [Fact]
    public void DateFiltersOnlyApplyToSearch()
    {
        var r = CommandLineOptions.Parse(new[] { "analyze", "/a", "--after", "2020-01-01" });

        Assert.NotNull(r.Error);
    }

    [Fact]
    public void SearchWithNoCriteriaIsUsageError()
    {
        var r = CommandLineOptions.Parse(new[] { "search", "--album", "/a" });

        Assert.NotNull(r.Error);
    }
}
