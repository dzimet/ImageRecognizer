using System;
using System.IO;

namespace PhotoAnalyzer
{
    public static class ModelLocator
    {
        public static string Resolve(string? explicitPath, string fileName)
        {
            if (explicitPath != null) return explicitPath;

            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (var depth = 0; depth < 8 && dir != null; depth++, dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "models", fileName);
                if (File.Exists(candidate)) return candidate;
            }

            throw new FileNotFoundException(
                $"'{fileName}' not found in any models/ directory. Run scripts/get-model.sh first.");
        }

        public static bool IsAvailable(string fileName)
        {
            try { return File.Exists(Resolve(null, fileName)); }
            catch (FileNotFoundException) { return false; }
        }
    }
}
