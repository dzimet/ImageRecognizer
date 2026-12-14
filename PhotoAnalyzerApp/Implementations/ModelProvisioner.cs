using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace PhotoAnalyzer
{
    public sealed record ModelProgress(string FileName, long DownloadedBytes, long TotalBytes);

    // Downloads checksum-pinned model artifacts on first run (P1-18). Every file
    // is verified against its SHA256 before it is published into place; a partial
    // download is kept as *.part and resumed via an HTTP Range request.
    public sealed class ModelProvisioner
    {
        private readonly HttpClient _http;

        public ModelProvisioner(HttpClient http) => _http = http;

        public async Task ProvisionAsync(
            string targetDir,
            IReadOnlyList<ModelAsset> files,
            IReadOnlyList<ModelZip> zips,
            IProgress<ModelProgress>? progress,
            CancellationToken ct = default)
        {
            Directory.CreateDirectory(targetDir);

            foreach (var asset in files)
            {
                var dest = Path.Combine(targetDir, asset.FileName);
                if (VerifySha(dest, asset.Sha256)) continue;
                await DownloadToFile(asset.Url, dest, asset.Sha256, asset.FileName, progress, ct);
            }

            foreach (var zip in zips)
            {
                if (zip.Members.All(m => VerifySha(Path.Combine(targetDir, m.Member), m.Sha256)))
                    continue;
                await ExtractZipMembers(zip, targetDir, progress, ct);
            }
        }

        // Best-effort sum of expected bytes for the artifacts still missing.
        public async Task<long> EstimateMissingBytes(
            string targetDir,
            IReadOnlyList<ModelAsset> files,
            IReadOnlyList<ModelZip> zips,
            CancellationToken ct = default)
        {
            long total = 0;
            foreach (var asset in files)
            {
                if (VerifySha(Path.Combine(targetDir, asset.FileName), asset.Sha256)) continue;
                total += await HeadLength(asset.Url, ct);
            }
            foreach (var zip in zips)
            {
                if (zip.Members.All(m => VerifySha(Path.Combine(targetDir, m.Member), m.Sha256))) continue;
                total += await HeadLength(zip.Url, ct);
            }
            return total;
        }

        private async Task<long> HeadLength(string url, CancellationToken ct)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Head, url);
                using var resp = await _http.SendAsync(req, ct);
                return resp.Content.Headers.ContentLength ?? -1;
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
            {
                return -1;
            }
        }

        private async Task DownloadToFile(
            string url, string dest, string? expectedSha, string displayName,
            IProgress<ModelProgress>? progress, CancellationToken ct)
        {
            var part = dest + $".{Environment.ProcessId}.part";
            long have = File.Exists(part) ? new FileInfo(part).Length : 0;

            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (have > 0) req.Headers.Range = new RangeHeaderValue(have, null);
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);

            if (resp.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                // The .part already holds the whole body; skip straight to verify.
            }
            else if (have > 0 && resp.StatusCode == HttpStatusCode.OK)
            {
                have = 0; // server ignored the Range: restart from scratch.
            }
            else if (!resp.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"{displayName}: HTTP {(int)resp.StatusCode}");
            }

            long contentLen = resp.Content.Headers.ContentLength ?? -1;
            long total = contentLen >= 0 ? have + contentLen : -1;

            var mode = have > 0 ? FileMode.Append : FileMode.Create;
            await using (var fs = new FileStream(part, mode, FileAccess.Write, FileShare.None))
            {
                if (have == 0) fs.SetLength(0);
                await using var src = await resp.Content.ReadAsStreamAsync(ct);
                var buf = new byte[81920];
                long downloaded = have;
                progress?.Report(new ModelProgress(displayName, downloaded, total));
                int n;
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    await fs.WriteAsync(buf.AsMemory(0, n), ct);
                    downloaded += n;
                    progress?.Report(new ModelProgress(displayName, downloaded, total));
                }
            }

            if (expectedSha != null && !VerifySha(part, expectedSha))
            {
                TryDelete(part); // a corrupt full download must not be resumed.
                throw new InvalidDataException($"{displayName}: sha256 mismatch (corrupt download or unexpected artifact)");
            }

            File.Move(part, dest, overwrite: true);
        }

        private async Task ExtractZipMembers(
            ModelZip zip, string targetDir, IProgress<ModelProgress>? progress, CancellationToken ct)
        {
            var tmp = Path.Combine(targetDir, $"{zip.FileName}.{Environment.ProcessId}.tmpzip");
            try
            {
                await DownloadToFile(zip.Url, tmp, expectedSha: null, zip.FileName, progress, ct);
                using var archive = ZipFile.OpenRead(tmp);
                foreach (var member in zip.Members)
                {
                    var entry = archive.Entries.FirstOrDefault(
                        e => string.Equals(Path.GetFileName(e.FullName), member.Member, StringComparison.OrdinalIgnoreCase));
                    if (entry == null)
                        throw new InvalidDataException($"{zip.FileName}: member '{member.Member}' not found in archive");

                    var dest = Path.Combine(targetDir, member.Member);
                    var memberPart = dest + $".{Environment.ProcessId}.part";
                    await using (var outStream = new FileStream(memberPart, FileMode.Create, FileAccess.Write, FileShare.None))
                    await using (var entryStream = entry.Open())
                    {
                        await entryStream.CopyToAsync(outStream, ct);
                    }
                    if (!VerifySha(memberPart, member.Sha256))
                    {
                        TryDelete(memberPart);
                        throw new InvalidDataException($"{member.Member}: sha256 mismatch inside {zip.FileName}");
                    }
                    File.Move(memberPart, dest, overwrite: true);
                    progress?.Report(new ModelProgress(member.Member, new FileInfo(dest).Length, new FileInfo(dest).Length));
                }
            }
            finally
            {
                TryDelete(tmp);
            }
        }

        public static bool VerifySha(string path, string expectedSha)
        {
            if (!File.Exists(path)) return false;
            try
            {
                using var fs = File.OpenRead(path);
                var hash = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
                return hash == expectedSha;
            }
            catch (IOException)
            {
                return false;
            }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
        }
    }
}
