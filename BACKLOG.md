# Backlog

## 1. Provider-agnostic image decoding (`IImageDecoder`) — do before ONNX work
Insert an interface between the analyzer and the image library so ImageSharp can be swapped
(e.g. for license-free SkiaSharp) with a one-line DI change and no analyzer changes.

```csharp
public interface IImageDecoder
{
    // Decodes and resizes to target dimensions, returning packed RGB bytes.
    RgbImage LoadRgb(string path, int width, int height);
}

public readonly record struct RgbImage(int Width, int Height, ReadOnlyMemory<byte> Rgb);
```

- `ImageSharpDecoder` is the first implementation; ONNX float normalization stays inside
  `LocalOnnxImageAnalyzer` (that's model-specific, not library-specific)
- Keeps ImageSharp out of every file except its adapter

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
- `.tif/.tiff` excluded from scanning (unpatched BigTIFF DoS in 3.1.x, GHSA-wmxv-xphr-5c9g)
