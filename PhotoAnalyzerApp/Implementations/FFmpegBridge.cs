using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace PhotoAnalyzer.Implementations
{
    // ADR-0002: HEIC/HEIF/AVIF are transcoded to temp JPEGs via ffmpeg on PATH
    // instead of being decoded in-process. Absent ffmpeg = log-and-skip.
    public static class FFmpegBridge
    {
        private static readonly HashSet<string> Bridgeable = new(StringComparer.OrdinalIgnoreCase)
        {
            ".heic", ".heif", ".avif"
        };

        private static readonly ConcurrentDictionary<string, string> Transcoded = new();
        private static volatile string? _probedExe;
        private static bool _probed;
        private static readonly object ProbeLock = new();

        public static bool IsBridgeable(string path) => Bridgeable.Contains(Path.GetExtension(path));

        // Test seam: force the probe result (null = probe PATH normally).
        public static void OverrideExecutableForTests(string? exe)
        {
            lock (ProbeLock)
            {
                _probed = true;
                _probedExe = exe;
            }
        }

        public static string? FindExecutable()
        {
            if (_probed) return _probedExe;
            lock (ProbeLock)
            {
                if (_probed) return _probedExe;
                _probedExe = Probe();
                _probed = true;
                return _probedExe;
            }
        }

        private static string? Probe()
        {
            var names = OperatingSystem.IsWindows()
                ? new[] { "ffmpeg.exe", "ffmpeg" }
                : new[] { "ffmpeg" };
            var pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                foreach (var name in names)
                {
                    var candidate = Path.Combine(dir.Trim(), name);
                    try
                    {
                        if (File.Exists(candidate)) return candidate;
                    }
                    catch (ArgumentException)
                    {
                    }
                }
            }
            return null;
        }

        // Returns the JPEG to decode for this photo (the original for plain formats,
        // a cached temp JPEG for bridgeable containers). Throws NotSupportedException
        // with an actionable message when the container needs ffmpeg and none is present.
        public static string ResolveDecodePath(string path)
        {
            if (!IsBridgeable(path)) return path;

            var exe = FindExecutable()
                ?? throw new NotSupportedException(
                    $"{Path.GetExtension(path)} needs ffmpeg on PATH (install ffmpeg, e.g. `apt install ffmpeg` / `brew install ffmpeg`)");

            var info = new FileInfo(path);
            if (!info.Exists) throw new FileNotFoundException("Photo not found", path);
            var cacheKey = $"{path}|{info.LastWriteTimeUtc.Ticks}|{info.Length}";
            return Transcoded.GetOrAdd(cacheKey, _ => Transcode(exe, path, info.LastWriteTimeUtc.Ticks));
        }

        private static string Transcode(string exe, string path, long mtimeTicks)
        {
            var dir = Path.Combine(Path.GetTempPath(), "photoanalyzer-decode");
            Directory.CreateDirectory(dir);
            var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{path}|{mtimeTicks}"))).ToLowerInvariant();
            var final = Path.Combine(dir, $"{hash}.jpg");
            if (File.Exists(final) && new FileInfo(final).Length > 0) return final;

            // ffmpeg infers the output muxer from the file extension, so the temp
            // .part file must itself end in .jpg (not ".jpg.<pid>.part").
            var part = Path.Combine(dir, $"{hash}.{Environment.ProcessId}.jpg");
            var args = $"-loglevel error -i \"{path}\" -frames:v 1 -vf \"scale='min(2048,iw)':-2\" -q:v 2 \"{part}\" -y";
            var psi = new ProcessStartInfo(exe, args)
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            try
            {
                using var process = Process.Start(psi)
                    ?? throw new NotSupportedException("Could not start ffmpeg");
                if (!process.WaitForExit(60_000))
                {
                    try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                    throw new NotSupportedException($"ffmpeg timed out on {path}");
                }
                var stderr = process.StandardError.ReadToEnd();
                if (process.ExitCode != 0 || !File.Exists(part) || new FileInfo(part).Length == 0)
                    throw new NotSupportedException(
                        $"ffmpeg failed to decode {Path.GetFileName(path)} (exit {process.ExitCode}): {FirstLine(stderr)}");
                File.Move(part, final, overwrite: true);
                return final;
            }
            finally
            {
                try { if (File.Exists(part)) File.Delete(part); } catch (IOException) { }
            }
        }

        private static string FirstLine(string text)
        {
            var line = (text ?? "").Split('\n').FirstOrDefault(l => !string.IsNullOrWhiteSpace(l))?.Trim();
            return string.IsNullOrEmpty(line) ? "no detail" : (line.Length > 160 ? line[..160] : line);
        }
    }
}
