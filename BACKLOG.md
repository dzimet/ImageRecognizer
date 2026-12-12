# Backlog

Story-level backlog behind the plans in `ROADMAP.md` (positioning, tier analysis, and
exit criteria live there). Phases ≈ quarters, 2027. Ordered within each phase;
effort S/M/L. Done items collapsed at the bottom.

## Phase 1 — Measurement + semantic search  *(NOW)*
| # | Story | Why | Effort |
|---|-------|-----|--------|
| ~~P1-1~~ | ~~Pipeline stage refactor: per-stage cache records keyed `(photo, stage, model_version, params)`; scene + face stages moved onto it~~ **DONE** — `stage_results` table, `SqliteStageCache` + `FaceStageCodec`; people line now re-derives every run from cached embeddings (labeling needs no cache invalidation); 92 tests | | |
| ~~P1-2~~ | ~~CLIP image-embedding stage (ViT-B/16 or SigLIP ONNX) stored in the album DB~~ **DONE** — `ClipImageEmbedder` (openai CLIP ViT-B/16 vision tower, 512-d L2-normalized) + `image_embeddings` table; runs as an independent `analyze` stage. Sanity on 400-photo sample: same-category cosine 0.646 vs 0.564 cross-category, nearest-neighbor category-correct 39/50 (~12% baseline) | | |
| P1-3 | `search --text "…"` and `find-similar <photo>` (cosine rank) | First shippable semantic search | S |
| P1-4 | Frozen eval suite in CI: curated tag ground truth from `testdata/sample/metadata.jsonl`, ~100 text queries with expected ids, face pair set; metrics tag F1 / recall@10 / face pairwise F1; baseline published | Without measurement we can't claim "incrementally better" — this is the year's keystone | M |
| P1-5 | Decide unit of trust: `faces.db` vs central catalog; shared-people-DB answer + ADR | Unblocks Phase 3 cross-album identities; decision, not code | S |

Exit: recall@10 ≥ 60% on eval set; baselines published; no-op analyze sub-second @400; tests green.

## Phase 2 — Keywording + metadata interop
| # | Story | Why | Effort |
|---|-------|-----|--------|
| P2-1 | ~4k-concept vocabulary (mined from freerangestock keywords) + CLIP multi-label classifier over P1-2 vectors | ImageNet-1k tags give 34% keyword agreement; concept classifier is the quality unlock | M |
| P2-2 | Description v2: concept tags replace MobileNetV2 (eval-gated); `--min-score` carried over | Caption trust; MobileNetV2 retires once eval proves it | S |
| P2-3 | EXIF read (date/GPS/camera) into catalog; `search --after/--before/--place` | Date/place queries are table stakes; GPS enables place grouping later | M |
| P2-4 | XMP sidecar keyword write (`--xmp`), Lightroom round-trip documented | Pro-workflow interop — the Mid-tier moat (was Icebox) | M |
| P2-5 | `dedup` verb: perceptual hash + CLIP near-duplicate report | Cheap after P1-2; market table stakes | S |
| P2-6 | Blur/quality score column + `audit --blur` report | Culling signal for pros; feeds future best-pick work | S |

Exit: tag F1 beats MobileNetV2 baseline by published margin; keywords visible in Lightroom; dedup finds injected clones.

## Phase 3 — Throughput, captions, face v2
| # | Story | Why | Effort |
|---|-------|-----|--------|
| P3-1 | GPU execution providers (DirectML/CUDA/CoreML) behind `--device auto`, CPU fallback | 50k-photo libraries need speed; GPU is the multiplier (was "batch parallelism", now properly scoped) | M |
| P3-2 | Batch pipeline: bounded parallelism + async decode prefetch; ≥ 5 photos/s with faces | End-to-end throughput target | M |
| P3-3 | Dense-caption generator behind `--captions dense` (SmolVLM/Qwen2.5-VL-class ONNX), ships only on eval win; template stays default | The "write alt text" quality lever — gated by P1-4, not vibes (was the "BLIP spike") | L |
| P3-4 | Landmark-affine alignment upgrade for ArcFace | Better embeddings on off-angle faces; design-doc item | S |
| P3-5 | Confidence-ranked cluster suggestions in review (similarity + temporal locality blend) | Review is the growth loop; make its first suggestion usually right | M |
| P3-6 | Cross-album shared people store (per P1-5 ADR) | Identities shouldn't be re-learned per folder | M |

Exit: ≥ 5 photos/s on GPU with eval outputs identical to CPU; face recall@0.45 improves; caption delta published win or lose.

## Phase 4 — Local server + web review
| # | Story | Why | Effort |
|---|-------|-----|--------|
| P4-1 | ASP.NET Core local service: search / clusters / labeling / timeline APIs | CLI review can't scale to human labeling; server is also the NAS/headless story (was "GUI", restructured) | L |
| P4-2 | Web review/label UI: face-crop grid per cluster, one-click name, merge/split, inline suggestions | Label 100 clusters < 10 min; the UX that closes the loop | M |
| P4-3 | OCR stage (PP-OCR-class ONNX) + text index joined into search | Signs/screenshots/receipts findable; Mid-tier table stakes | M |
| P4-4 | fsnotify-driven watcher replacing cron | Daily-use friction | S |

Exit: 100-cluster labeling dogfooded in-browser; server/CLI parity documented; OCR text searchable.

## Icebox (unstructured, no phase)
- Cloud analyzer swap — contradicts the local-first stance (roadmap non-goal)
- Video understanding, memories/reels — blocked on proven search quality
- Pet/animal identity — adjacent to face pipeline; revisit when faces v2 lands

---

## Done

### Foundation (original backlog 1–5)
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

### Hardening & scale (N1–N5, 2026-12)
- N1 `--min-score` tag floor (top tag always kept)
- N2 incremental `analysis_cache`; `--force` bypass
- N3 prune face+cache rows for deleted photos (enrollment templates kept)
- N4 `enroll --face N` for group photos
- N5 persisted clustering + `label --cluster`; review shows clusters
- Sample dataset: `scripts/get_sample_dataset.py` → 400 freerangestock photos +
  `metadata.jsonl` ground-truth (400/400 analyzed 0 failures ~2 min; rerun 0.5s;
  34% loose keyword agreement — the baseline Phase 1 measures against)

## Known constraints
- ImageSharp pinned to 3.1.12 (key-free); 3.2.x/4.x require a license key for Release builds
- `.tif/.tiff` excluded from scanning: the only unpatched 3.1.x CVEs are TIFF-decoder-only —
  BigTIFF DoS (GHSA-wmxv-xphr-5c9g) and tiled-fax heap OOB write (GHSA-v76p-62qx-wwq2, High).
  The extension allowlist keeps those code paths unreachable; revisit if TIFF support is wanted
- NU1902/NU1903 warnings during restore are expected for the same reason and safe to ignore
  while the TIFF exclusion holds (`NuGetAuditMode` can scope audit to direct+if needed)
