# Backlog

Prioritized as Now / Next / Later / Icebox (product-owner review, 2026-12).
Done items are collapsed at the bottom.

## Now — make daily use feel good
| # | Story | Why | Effort |
|---|-------|-----|--------|
| N1 | ~~`--min-score <0..1>` tag floor for `analyze` (default 0.10; top tag always kept)~~ — DONE | Alt text like "volleyball (11%), …, diaper (3%)" is noise that erodes trust | S |
| N2 | ~~Incremental scanning: cache per-photo result (path + mtime + size + settings), process only new/changed files; `--force` bypasses~~ — DONE (`analysis_cache` table in `<album>/faces.db`) | One new photo shouldn't trigger a full re-scan of a 5k-photo album | M |
| N3 | ~~Reconcile/prune: drop face + cache rows for photos deleted from the album (runs during `analyze`)~~ — DONE (enrollment templates deliberately kept) | `search`/`review` must never reference deleted photos | S (fell out of N2) |

## Next — enrollment loop that fits family photos
| # | Story | Why | Effort |
|---|-------|-----|--------|
| N4 | ~~`enroll --person X photo.jpg --face N` (select among detected faces; error output lists boxes)~~ — DONE | Family snapshots are group photos; hard-rejecting ≠1 face gates the whole feature | S |
| N5 | ~~Cluster unknown faces; `review` shows clusters, labeling a cluster enrolls all members~~ — DONE (`label --person X --album DIR --cluster N`; `faces.cluster_id` rebuilt on analyze/review/label) | Face-by-face review is hopeless at album scale; turns review into the growth loop (design doc M3) | M |

## Later — hold, with reasons
- `--force` re-embed on model upgrade (model_version in DB; N2's cache covers scene side)
- Batch parallelism (`Parallel.ForEachAsync`, bounded) — only worth it after N2 shrinks work
- Shared people-DB across albums (`--db`) — small change, but decide the privacy/unit-of-trust model first

## Icebox
- EXIF/XMP embedding (sidecars already cover interop with PhotoPrism & co.)
- GUI (CLI dogfooding isn't finished; no evidence yet)
- Cloud analyzer swap (Azure/OpenAI) — contradicts the all-local privacy stance

## Evaluation worth doing before committing
- Caption model (BLIP-class ONNX) replacing top-5 tags: the biggest quality lever on
  "write alt text", but a multi-hundred-MB model + design spike. Timebox an eval once N1–N3 ship.

---

## Done

### Core (original backlog 1–5)
1. `IImageDecoder` + `ImageSharpDecoder` — ImageSharp confined to one adapter file
2. Model acquisition — `scripts/get-model.sh`; `imagenet_classes.txt` ordering verified
3. `LocalOnnxImageAnalyzer` — MobileNetV2, logits→softmax, top-5; dog.jpg → Samoyed (93%)
4. Gated integration test (`IntegrationTest.AnalyzerRuns`)
5. `--sidecars` alt-text output (`SidecarUserInterface` + `CompositeUserInterface`)

### Face recognition F1–F5 (see FaceRecognitionDesign.md)
- F1 buffalo_l acquisition (det_10g + w600k_r50), .NET verified against insightface reference (±0.01 cosine)
- F2 detect → letterbox-640 + anchor decode + greedy NMS → 5-point landmark similarity-align → embed (512-d, L2)
- F3 `SqliteFaceRepository` (`<album>/faces.db`), max-over-templates cosine, threshold 0.45
- F4 verbs `analyze`/`enroll`/`search`/`review` + people line in descriptions
- F5 55 tests green; test portraits same-person 0.59–0.78, different-person ≤0.10
  (artsy RETRAT pair scores 0.27 in the reference too — model behavior, not a bug)

## Known constraints
- ImageSharp pinned to 3.1.12 (key-free); 3.2.x/4.x require a license key for Release builds
- `.tif/.tiff` excluded from scanning: the only unpatched 3.1.x CVEs are TIFF-decoder-only —
  BigTIFF DoS (GHSA-wmxv-xphr-5c9g) and tiled-fax heap OOB write (GHSA-v76p-62qx-wwq2, High).
  The extension allowlist keeps those code paths unreachable; revisit if TIFF support is wanted
- NU1902/NU1903 warnings during restore are expected for the same reason and safe to ignore
  while the TIFF exclusion holds (`NuGetAuditMode` can scope audit to direct+if needed)
