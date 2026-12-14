using System;
using System.Collections.Generic;
using System.Globalization;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;

namespace PhotoAnalyzer.Implementations
{
    public record PhotoExif(DateTime? TakenAt, double? Latitude, double? Longitude, string? CameraMake, string? CameraModel)
    {
        public bool HasAny => TakenAt != null || Latitude != null || CameraMake != null;
    }

    public static class ExifReader
    {
        public static PhotoExif? Read(string path)
        {
            path = ImageByteResolver.ResolveDecodePath(path);
            var info = Image.Identify(path);
            var exif = info?.Metadata.ExifProfile;
            if (exif == null) return null;

            DateTime? takenAt = null;
            foreach (var value in new[]
            {
                GetTag(exif, ExifTag.DateTimeOriginal),
                GetTag(exif, ExifTag.DateTimeDigitized),
                GetTag(exif, ExifTag.DateTime)
            })
            {
                if (TryParseExifDateTime(value, out var parsed)) { takenAt = parsed; break; }
            }

            double? lat = ReadGpsCoordinate(exif, ExifTag.GPSLatitude, GetTag(exif, ExifTag.GPSLatitudeRef));
            double? lon = ReadGpsCoordinate(exif, ExifTag.GPSLongitude, GetTag(exif, ExifTag.GPSLongitudeRef));
            if (lat == null) lon = null;

            var result = new PhotoExif(takenAt, lat, lon, Clean(GetTag(exif, ExifTag.Make)), Clean(GetTag(exif, ExifTag.Model)));
            return result.HasAny ? result : null;
        }

        private static string? GetTag(ExifProfile exif, ExifTag<string> tag)
        {
            return exif.TryGetValue(tag, out IExifValue<string>? value) ? value?.Value : null;
        }

        private static double? ReadGpsCoordinate(ExifProfile exif, ExifTag<Rational[]> tag, string? reference)
        {
            if (!exif.TryGetValue(tag, out IExifValue<Rational[]>? value) ||
                value?.Value == null || value.Value.Length < 3)
                return null;

            static double Degrees(Rational r) => r.Denominator == 0 ? 0 : (double)r.Numerator / r.Denominator;

            var degrees = Degrees(value.Value[0]) + Degrees(value.Value[1]) / 60 + Degrees(value.Value[2]) / 3600;
            if (reference is "S" or "W") degrees = -degrees;
            if (degrees is < -90 or > 90 || double.IsNaN(degrees)) return null;
            return degrees;
        }

        public static bool TryParseExifDateTime(string? value, out DateTime parsed)
        {
            parsed = default;
            if (string.IsNullOrWhiteSpace(value)) return false;
            var formats = new[] { "yyyy:MM:dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss", "yyyy:MM:dd", "yyyy-MM-dd" };
            return DateTime.TryParseExact(value.Trim(), formats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out parsed);
        }

        private static string? Clean(string? s) =>
            string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }
}
