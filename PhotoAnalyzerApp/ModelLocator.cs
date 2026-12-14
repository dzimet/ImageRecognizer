using System;
using System.IO;

namespace PhotoAnalyzer
{
    public static class ModelLocator
    {
        public static string Resolve(string? explicitPath, string fileName)
        {
            if (explicitPath != null) return explicitPath;

            var fromEnvironment = Environment.GetEnvironmentVariable("PHOTOANALYZER_MODELS");
            if (!string.IsNullOrWhiteSpace(fromEnvironment))
            {
                var candidate = Path.Combine(fromEnvironment, fileName);
                if (File.Exists(candidate)) return candidate;
            }

            var cacheCandidate = Path.Combine(ProvisionDirectory(), fileName);
            if (File.Exists(cacheCandidate)) return cacheCandidate;

            foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            {
                var dir = new DirectoryInfo(start);
                for (var depth = 0; depth < 8 && dir != null; depth++, dir = dir.Parent)
                {
                    var candidate = Path.Combine(dir.FullName, "models", fileName);
                    if (File.Exists(candidate)) return candidate;
                }
            }

            throw new FileNotFoundException(
                $"'{fileName}' not found. Models are downloaded automatically on the first "
                + "`analyze` run, or run scripts/get-model.sh, or set PHOTOANALYZER_MODELS " +
                "to a directory containing the model files.");
        }

        // Where first-run model downloads land: the PHOTOANALYZER_MODELS override
        // if set, otherwise a per-user cache directory.
        public static string ProvisionDirectory()
        {
            var fromEnvironment = Environment.GetEnvironmentVariable("PHOTOANALYZER_MODELS");
            if (!string.IsNullOrWhiteSpace(fromEnvironment)) return fromEnvironment;
            var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(baseDir))
                baseDir = Path.Combine(Path.GetTempPath(), "photoanalyzer");
            return Path.Combine(baseDir, "photoanalyzer", "models");
        }

        public static bool IsAvailable(string fileName)
        {
            try { return File.Exists(Resolve(null, fileName)); }
            catch (FileNotFoundException) { return false; }
        }
    }
}
