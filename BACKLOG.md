# Backlog

## 1. ~~Provider-agnostic image decoding (`IImageDecoder`)~~ — DONE
`IImageDecoder.LoadRgb(path, w, h)` + `ImageSharpDecoder` adapter; ImageSharp is now confined
to that single file. Swapping to SkiaSharp = new adapter + one DI line.

## 2. ~~Model acquisition~~ — DONE
`scripts/get-model.sh` (gitignored `models/`). Labels: pytorch/hub `imagenet_classes.txt`
(same ILSVRC-2012 class ordering as the model; verified empirically).


## 3. ~~Real `LocalOnnxImageAnalyzer`~~ — DONE
MobileNetV2: 224x224 RGB from `IImageDecoder`, pixels /255 NCHW; model emits logits, softmax
applied in the analyzer; top-5 tags; `IDisposable` session. Verified: dog.jpg -> Samoyed (93%).


## 4. ~~Un-skip integration test~~ — DONE
`IntegrationTest.AnalyzerRuns` runs whenever `models/` is populated (skips itself otherwise).


## 5. ~~Alt-text output~~ — DONE
`--sidecars` writes `<image>.txt` via `SidecarUserInterface` (+ `CompositeUserInterface`).
EXIF/XMP `ImageDescription` embedding was deliberately left out (clunky in ImageSharp 3.1.x);
possible future addition.

## Future ideas
- Batch parallelism (`Parallel.ForEachAsync` with bounded degree) for large albums
- EXIF/XMP embedding of the description
- Confidence threshold / "minimum tag score" option
- Windows GUI or Blazor front end via `IUserInterface`

## Known constraints
- ImageSharp pinned to 3.1.12 (key-free); 3.2.x/4.x require a license key for Release builds
- `.tif/.tiff` excluded from scanning: the only unpatched 3.1.x CVEs are TIFF-decoder-only —
  BigTIFF DoS (GHSA-wmxv-xphr-5c9g) and tiled-fax heap OOB write (GHSA-v76p-62qx-wwq2, High).
  The extension allowlist keeps those code paths unreachable; revisit if TIFF support is wanted
- NU1902/NU1903 warnings during restore are expected for the same reason and safe to ignore
  while the TIFF exclusion holds (`NuGetAuditMode` can scope audit to direct+if needed)
