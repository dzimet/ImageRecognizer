using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.IO.Compression;
using PhotoAnalyzer;

namespace PhotoAnalyzerTests
{
    internal sealed class LocalModelServer : IDisposable
    {
        private readonly HttpListener _listener;
        private readonly Task _loop;

        // name -> full body. Range requests are honoured for any entry.
        public Dictionary<string, byte[]> Files { get; } = new();
        public int Requests;

        public string BaseUrl { get; }

        public LocalModelServer()
        {
            int port;
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            BaseUrl = $"http://127.0.0.1:{port}/";
            _listener = new HttpListener();
            _listener.Prefixes.Add(BaseUrl);
            _listener.Start();
            _loop = Task.Run(serve);
        }

        private async Task serve()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await _listener.GetContextAsync(); }
                catch { return; }
                Interlocked.Increment(ref Requests);
                var name = ctx.Request.Url!.AbsolutePath.TrimStart('/');
                if (!Files.TryGetValue(name, out var body))
                {
                    ctx.Response.StatusCode = 404;
                    ctx.Response.Close();
                    continue;
                }
                long start = 0;
                var range = ctx.Request.Headers["Range"];
                bool partial = false;
                if (range != null && range.StartsWith("bytes=") &&
                    long.TryParse(range.Substring(6).Split('-')[0], out var from) && from < body.Length)
                {
                    start = from; partial = true;
                }
                var slice = body.AsSpan((int)start).ToArray();
                ctx.Response.ContentLength64 = slice.Length;
                if (partial)
                {
                    ctx.Response.StatusCode = 206;
                    ctx.Response.Headers["Content-Range"] = $"bytes {start}-{body.Length - 1}/{body.Length}";
                }
                if (!string.Equals(ctx.Request.HttpMethod, "HEAD", StringComparison.OrdinalIgnoreCase))
                    await ctx.Response.OutputStream.WriteAsync(slice);
                ctx.Response.Close();
            }
        }

        public void Dispose()
        {
            try { _listener.Stop(); } catch { }
            try { _listener.Close(); } catch { }
        }
    }

    public class ModelProvisionerTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), $"modelprov_{Guid.NewGuid():N}");
        private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };

        private static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

        private static ModelAsset Asset(string url, byte[] body, string name) =>
            new(name, url, Sha(body));

        public ModelProvisionerTests() => Directory.CreateDirectory(_dir);

        [Fact]
        public async Task DownloadsAndVerifiesFullArtifact()
        {
            using var srv = new LocalModelServer();
            var body = Encoding.UTF8.GetBytes("hello-model-" + Guid.NewGuid());
            srv.Files["a.bin"] = body;
            var prov = new ModelProvisioner(_http);
            await prov.ProvisionAsync(_dir, new[] { Asset(srv.BaseUrl + "a.bin", body, "a.bin") },
                Array.Empty<ModelZip>(), null);
            Assert.Equal(body, File.ReadAllBytes(Path.Combine(_dir, "a.bin")));
            Assert.False(Directory.EnumerateFiles(_dir, "*.part").Any());
        }

        [Fact]
        public async Task ChecksumMismatchThrowsAndPublishesNothing()
        {
            using var srv = new LocalModelServer();
            srv.Files["bad.bin"] = new byte[] { 1, 2, 3 };
            var prov = new ModelProvisioner(_http);
            var asset = new ModelAsset("bad.bin", srv.BaseUrl + "bad.bin", Sha(new byte[] { 9, 9, 9 }));
            await Assert.ThrowsAsync<InvalidDataException>(
                () => prov.ProvisionAsync(_dir, new[] { asset }, Array.Empty<ModelZip>(), null));
            Assert.False(File.Exists(Path.Combine(_dir, "bad.bin")));
            Assert.False(Directory.EnumerateFiles(_dir, "*.part").Any());
        }

        [Fact]
        public async Task ResumesPartialViaRange()
        {
            using var srv = new LocalModelServer();
            var body = new byte[20000];
            new Random(1234).NextBytes(body);
            srv.Files["r.bin"] = body;

            // Pre-seed a correct prefix as the .part a previous run would have left.
            int half = body.Length / 2;
            var part = Path.Combine(_dir, $"r.bin.{Environment.ProcessId}.part");
            File.WriteAllBytes(part, body.AsSpan(0, half).ToArray());
            int before = srv.Requests;

            var prov = new ModelProvisioner(_http);
            await prov.ProvisionAsync(_dir, new[] { Asset(srv.BaseUrl + "r.bin", body, "r.bin") },
                Array.Empty<ModelZip>(), null);

            Assert.Equal(body, File.ReadAllBytes(Path.Combine(_dir, "r.bin")));
            Assert.False(File.Exists(part));
            Assert.Equal(1, srv.Requests - before); // single resumed request
        }

        [Fact]
        public async Task SkipsAlreadyValidFileWithoutRequest()
        {
            using var srv = new LocalModelServer();
            var body = new byte[] { 7, 7 };
            srv.Files["ok.bin"] = body;
            File.WriteAllBytes(Path.Combine(_dir, "ok.bin"), body);
            var prov = new ModelProvisioner(_http);
            await prov.ProvisionAsync(_dir, new[] { Asset(srv.BaseUrl + "ok.bin", body, "ok.bin") },
                Array.Empty<ModelZip>(), null);
            Assert.Equal(0, srv.Requests);
        }

        [Fact]
        public async Task ExtractsZipMembersAndVerifies()
        {
            using var srv = new LocalModelServer();
            var det = new byte[] { 10, 11, 12, 13 };
            var w = new byte[] { 20, 21, 22 };
            using var zipMs = new MemoryStream();
            using (var z = new ZipArchive(zipMs, ZipArchiveMode.Create, true))
            {
                AddEntry(z, "detection/det_10g.onnx", det);
                AddEntry(z, "recognition/w600k_r50.onnx", w);
            }
            srv.Files["pack.zip"] = zipMs.ToArray();

            var zip = new ModelZip("pack.zip", srv.BaseUrl + "pack.zip", new[]
            {
                new ModelZipMember("det_10g.onnx", Sha(det)),
                new ModelZipMember("w600k_r50.onnx", Sha(w)),
            });
            var prov = new ModelProvisioner(_http);
            await prov.ProvisionAsync(_dir, Array.Empty<ModelAsset>(), new[] { zip }, null);

            Assert.Equal(det, File.ReadAllBytes(Path.Combine(_dir, "det_10g.onnx")));
            Assert.Equal(w, File.ReadAllBytes(Path.Combine(_dir, "w600k_r50.onnx")));
            Assert.False(Directory.EnumerateFiles(_dir, "*.tmpzip").Any());
        }

        [Fact]
        public async Task ZipMemberShaMismatchThrows()
        {
            using var srv = new LocalModelServer();
            using var zipMs = new MemoryStream();
            using (var z = new ZipArchive(zipMs, ZipArchiveMode.Create, true))
                AddEntry(z, "det_10g.onnx", new byte[] { 1 });
            srv.Files["p.zip"] = zipMs.ToArray();

            var zip = new ModelZip("p.zip", srv.BaseUrl + "p.zip",
                new[] { new ModelZipMember("det_10g.onnx", Sha(new byte[] { 2 })) });
            var prov = new ModelProvisioner(_http);
            await Assert.ThrowsAsync<InvalidDataException>(
                () => prov.ProvisionAsync(_dir, Array.Empty<ModelAsset>(), new[] { zip }, null));
        }

        [Fact]
        public async Task EstimateSumsContentLengths()
        {
            using var srv = new LocalModelServer();
            srv.Files["e1"] = new byte[100];
            srv.Files["e2"] = new byte[300];
            var prov = new ModelProvisioner(_http);
            var assets = new[]
            {
                Asset(srv.BaseUrl + "e1", srv.Files["e1"], "e1"),
                Asset(srv.BaseUrl + "e2", srv.Files["e2"], "e2"),
            };
            var est = await prov.EstimateMissingBytes(_dir, assets, Array.Empty<ModelZip>());
            Assert.Equal(400, est);
        }

        [Fact]
        public void CatalogChecksumsMatchScriptsFile()
        {
            var file = FindRepoFile("scripts/model-checksums.txt");
            Assert.NotNull(file);
            var expected = File.ReadAllLines(file!)
                .Where(l => l.Trim().Length > 0)
                .Select(l => l.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                .ToDictionary(p => Path.GetFileName(p[1]), p => p[0]);
            foreach (var asset in ModelCatalog.Files)
            {
                Assert.True(expected.TryGetValue(asset.FileName, out var sha), $"no scripts entry for {asset.FileName}");
                Assert.Equal(sha, asset.Sha256);
            }
            foreach (var zip in ModelCatalog.Zips)
                foreach (var m in zip.Members)
                {
                    Assert.True(expected.TryGetValue(m.Member, out var sha), $"no scripts entry for {m.Member}");
                    Assert.Equal(sha, m.Sha256);
                }
        }

        [Fact]
        public void ProvisionDirectoryHonoursEnvOverride()
        {
            var dir = Path.Combine(_dir, "envmodels");
            Environment.SetEnvironmentVariable("PHOTOANALYZER_MODELS", dir);
            try { Assert.Equal(dir, ModelLocator.ProvisionDirectory()); }
            finally { Environment.SetEnvironmentVariable("PHOTOANALYZER_MODELS", null); }
        }

        private static void AddEntry(ZipArchive z, string name, byte[] content)
        {
            var e = z.CreateEntry(name);
            using var s = e.Open();
            s.Write(content, 0, content.Length);
        }

        private static string? FindRepoFile(string relative)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, relative);
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }

        public void Dispose()
        {
            try { Directory.Delete(_dir, true); } catch (IOException) { }
            _http.Dispose();
        }
    }
}
