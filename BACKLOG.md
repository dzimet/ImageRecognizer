# Backlog

## 1. ~~Provider-agnostic image decoding (`IImageDecoder`)~~ — DONE
`IImageDecoder.LoadRgb(path, w, h)` + `ImageSharpDecoder` adapter; ImageSharp is now confined
to that single file. Swapping to SkiaSharp = new adapter + one DI line.

## 2. Model acquisition
Download script/instructions for MobileNetV2 ONNX + ImageNet label file (referenced by the
design doc but nonexistent). Exclude downloaded model files from git.

## 3. Real `LocalOnnxImageAnalyzer`
Preprocess via `IImageDecoder`, run `InferenceSession`, softmax, top-5 tags.
Implement `IDisposable` to release the session.

## 4. Un-skip integration test
`IntegrationTest.AnalyzerRuns` once a model is available (or gate on model presence).

## 5. Alt-text output
Per README's purpose: write descriptions to sidecar `.txt` files (and/or embed EXIF/XMP
`ImageDescription`) instead of console-only output.

## Known constraints
- ImageSharp pinned to 3.1.12 (key-free); 3.2.x/4.x require a license key for Release builds
- `.tif/.tiff` excluded from scanning: the only unpatched 3.1.x CVEs are TIFF-decoder-only —
  BigTIFF DoS (GHSA-wmxv-xphr-5c9g) and tiled-fax heap OOB write (GHSA-v76p-62qx-wwq2, High).
  The extension allowlist keeps those code paths unreachable; revisit if TIFF support is wanted
- NU1902/NU1903 warnings during restore are expected for the same reason and safe to ignore
  while the TIFF exclusion holds (`NuGetAuditMode` can scope audit to direct+if needed)
