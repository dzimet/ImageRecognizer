using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace PhotoAnalyzer
{
    // First-run bootstrap (P1-18): if any pinned model is missing, download the
    // set into ModelLocator.ProvisionDirectory() with progress + a disk check.
    // Opt out of network with PHOTOANALYZER_NO_DOWNLOAD=1 (stages then log-and-skip).
    public static class ModelSetup
    {
        public static IReadOnlyList<string> Missing() =>
            ModelCatalog.RequiredFileNames.Where(n => !ModelLocator.IsAvailable(n)).ToList();

        public static async Task RunAsync(CancellationToken ct = default)
        {
            var missing = Missing();
            if (missing.Count == 0) return;

            if (Environment.GetEnvironmentVariable("PHOTOANALYZER_NO_DOWNLOAD") == "1")
            {
                Console.Error.WriteLine(
                    $"note: {missing.Count} model file(s) missing and auto-download is disabled " +
                    "(PHOTOANALYZER_NO_DOWNLOAD=1); affected stages will be skipped.");
                return;
            }

            var dir = ModelLocator.ProvisionDirectory();
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            var provisioner = new ModelProvisioner(http);
            try
            {
                var estimate = await provisioner.EstimateMissingBytes(dir, ModelCatalog.Files, ModelCatalog.Zips, ct);
                EnsureDiskSpace(dir, estimate);
                Console.Error.WriteLine(
                    $"first run: downloading {missing.Count} model file(s) " +
                    $"(~{Math.Max(0, estimate) / (1024 * 1024)} MB) into {dir}");
                await provisioner.ProvisionAsync(
                    dir, ModelCatalog.Files, ModelCatalog.Zips, new ConsoleModelProgress(), ct);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    $"note: model download failed ({ex.Message}); affected stages will be skipped.");
            }
        }

        private static void EnsureDiskSpace(string dir, long neededBytes)
        {
            if (neededBytes <= 0) return;
            var root = Path.GetPathRoot(Path.GetFullPath(dir));
            if (string.IsNullOrEmpty(root)) return;
            long free;
            try { free = new DriveInfo(root).AvailableFreeSpace; }
            catch (Exception) { return; }
            const long headroom = 200L * 1024 * 1024;
            if (free < neededBytes + headroom)
                throw new IOException(
                    $"only {free / (1024 * 1024)} MB free on {root}; need ~{neededBytes / (1024 * 1024)} MB " +
                    "plus headroom for models");
        }

        private sealed class ConsoleModelProgress : IProgress<ModelProgress>
        {
            private string _last = "";
            private int _lastBucket = -1;

            public void Report(ModelProgress p)
            {
                var label = p.FileName;
                int bucket;
                string line;
                if (p.TotalBytes > 0)
                {
                    var pct = (int)(p.DownloadedBytes * 100 / p.TotalBytes);
                    bucket = pct / 5;
                    line = $"  {label}: {pct}% ({p.DownloadedBytes / (1024 * 1024)}/{p.TotalBytes / (1024 * 1024)} MB)";
                }
                else
                {
                    bucket = (int)(p.DownloadedBytes / (8 * 1024 * 1024));
                    line = $"  {label}: {p.DownloadedBytes / (1024 * 1024)} MB";
                }
                if (label != _last) { _last = label; _lastBucket = -1; }
                if (bucket == _lastBucket && p.DownloadedBytes < p.TotalBytes) return;
                _lastBucket = bucket;
                Console.Error.WriteLine(line);
            }
        }
    }
}
