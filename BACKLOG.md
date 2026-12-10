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

# Face recognition (see FaceRecognitionDesign.md)

## F1. ~~Model acquisition (SCRFD + ArcFace)~~ — DONE
`get-model.sh` extracts `det_10g.onnx` + `w600k_r50.onnx` from the insightface `buffalo_l`
pack (MIT weights). Tensor layouts verified against the insightface reference; the .NET
pipeline reproduces reference embeddings (cosine within ~0.01 on same images).

## F2. ~~Face pipeline interfaces + ONNX implementations~~ — DONE
`IFaceDetector` (SCRFD anchor decode + greedy NMS), `IFaceEmbedder` (ArcFace 512-d,
L2-normalized), `IFaceAnalyzer` orchestrating letterbox-640 → detect → 5-point landmark
similarity-align (`FaceAlignment`) → embed. Landmark alignment landed instead of the
originally-planned loose box crop.

## F3. ~~`SqliteFaceRepository` + cosine matcher~~ — DONE
`<album>/faces.db` (gitignored): people / templates (one per enrollment photo) / faces
(`ReplacePhotoFaces` rewrites all faces of a photo atomically). Max-over-templates cosine
match, threshold 0.45; unrecognized faces stored unmatched.

## F4. ~~CLI subcommands: analyze / enroll / search / review~~ — DONE
`analyze` default verb; `enroll --person` (rejects photos with 0 or >1 faces);
`search --person` lists matching photos; `review` lists unknowns with ranked candidates.
People line: `With: Alice, Bob.` / `With 1 unrecognized person.`

## F5. ~~Tests + real-image verification~~ — DONE
Unit tests (repository, NMS/IoU, alignment, math, CLI) + gated integration test
(`FacePipelineTests`) on Wikimedia portraits from `scripts/get-testdata.sh`: same-person
0.59–0.78, different-person ≤0.10, crowd photo picks Linus out of 4 faces.
Note: an artsy same-person pair (RETRAT series) scored only 0.27 — reference implementation
scores the same, so that is model behavior, not a bug; test images are ordinary event photos.

## Later
- Cluster unknown faces (label a cluster, not a photo) for large albums
- `--force` re-embed on model upgrade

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
