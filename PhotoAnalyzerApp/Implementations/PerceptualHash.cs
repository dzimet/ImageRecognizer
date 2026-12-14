using System;
using System.Collections.Generic;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhotoAnalyzer.Implementations
{
    public static class PerceptualHash
    {
        public const int DefaultMaxDistance = 10;

        public static ulong DHash(Image<Rgb24> image)
        {
            using var small = image.Clone(x =>
            {
                x.Grayscale();
                x.Resize(new ResizeOptions { Mode = ResizeMode.Pad, Size = new SixLabors.ImageSharp.Size(9, 8) });
            });

            ulong hash = 0;
            for (var y = 0; y < 8; y++)
                for (var x = 0; x < 8; x++)
                {
                    var left = small[x, y].R;
                    var right = small[x + 1, y].R;
                    if (left > right) hash |= 1UL << (y * 8 + x);
                }
            return hash;
        }

        public static ulong DHashFile(string path)
        {
            path = ImageByteResolver.ResolveDecodePath(path);
            using var image = Image.Load<Rgb24>(path);
            return DHash(image);
        }

        public static int Hamming(ulong a, ulong b) => System.Numerics.BitOperations.PopCount(a ^ b);
    }

    public sealed class DedupGrouper
    {
        private readonly int[] _parent;

        public DedupGrouper(int count)
        {
            _parent = new int[count];
            for (var i = 0; i < count; i++) _parent[i] = i;
        }

        private int Find(int i)
        {
            while (_parent[i] != i)
            {
                _parent[i] = _parent[_parent[i]];
                i = _parent[i];
            }
            return i;
        }

        public void Union(int a, int b)
        {
            var ra = Find(a);
            var rb = Find(b);
            if (ra != rb) _parent[rb] = ra;
        }

        public IReadOnlyList<IReadOnlyList<int>> Groups(int minSize = 2)
        {
            var map = new Dictionary<int, List<int>>();
            for (var i = 0; i < _parent.Length; i++)
            {
                if (!map.TryGetValue(Find(i), out var list)) map[Find(i)] = list = new List<int>();
                list.Add(i);
            }
            var groups = new List<IReadOnlyList<int>>();
            foreach (var list in map.Values)
                if (list.Count >= minSize) groups.Add(list);
            groups.Sort((a, b) => a[0].CompareTo(b[0]));
            return groups;
        }
    }
}
