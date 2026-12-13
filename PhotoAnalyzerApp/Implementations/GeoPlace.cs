using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace PhotoAnalyzer.Implementations
{
    public static class GeoPlace
    {
        public record Place(string Name, string Country, double Lat, double Lon);

        private const double MatchRadiusKm = 300;
        private static readonly Lazy<List<Place>> _places = new(Load);

        public static IReadOnlyList<Place> All => _places.Value;

        public static string? Reverse(double lat, double lon)
        {
            Place? best = null;
            var bestKm = double.MaxValue;
            foreach (var p in _places.Value)
            {
                var km = HaversineKm(lat, lon, p.Lat, p.Lon);
                if (km < bestKm) { bestKm = km; best = p; }
            }
            return best != null && bestKm <= MatchRadiusKm ? $"{best.Name}, {best.Country}" : null;
        }

        public static Place? Resolve(string query)
        {
            foreach (var p in _places.Value)
                if (Name(p).Equals(query.Trim(), StringComparison.OrdinalIgnoreCase)) return p;
            Place? partial = null;
            foreach (var p in _places.Value)
            {
                var name = Name(p);
                if (name.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase) &&
                    (partial == null || name.Length < Name(partial).Length))
                    partial = p;
            }
            return partial;
        }

        public static bool Within(double lat, double lon, Place place) =>
            HaversineKm(lat, lon, place.Lat, place.Lon) <= MatchRadiusKm;

        private static string Name(Place p) => $"{p.Name}, {p.Country}";

        private static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
        {
            var dLat = (lat2 - lat1) * Math.PI / 180;
            var dLon = (lon2 - lon1) * Math.PI / 180;
            var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                    Math.Cos(lat1 * Math.PI / 180) * Math.Cos(lat2 * Math.PI / 180) *
                    Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            return 6371 * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        }

        private static List<Place> Load()
        {
            var list = new List<Place>();
            string? path = null;
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "assets", "places.csv");
                if (File.Exists(candidate)) { path = candidate; break; }
            }
            if (path == null) return list;

            foreach (var line in File.ReadAllLines(path))
            {
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#')) continue;
                var parts = line.Split(',');
                if (parts.Length != 4) continue;
                if (double.TryParse(parts[2], CultureInfo.InvariantCulture, out var lat) &&
                    double.TryParse(parts[3], CultureInfo.InvariantCulture, out var lon))
                    list.Add(new Place(parts[0].Trim(), parts[1].Trim(), lat, lon));
            }
            return list;
        }
    }
}
