# Product Roadmap — 2027

Positioning: **the scriptable, local-first photo-understanding engine.** Headless core
(CLI now, local server + web later), every model stage versioned and incremental, every
quality claim measured. We compete with Excire/Immich/digiKam on architecture and
*proven* quality — not with Google/Apple on assistants.

## Where we stand (2026-12)

Assets: face pipeline with review/label growth loop (detect→embed→match→cluster→label→
re-match), incremental model-versioned caching, local-first + SQLite per album, scriptable
CLI, a 400-photo evaluation sample with freerangestock keyword/description metadata.

Honest gaps: ImageNet-1k MobileNetV2 scene tags (~34% loose keyword agreement), template
captions, **no text search**, no EXIF/GPS/XMP (no Lightroom interop), no OCR, no quality
measurement wired into CI, CLI-only review doesn't scale to human labeling.

Market tiers:
| Tier | Who | What they ship |
|------|-----|----------------|
| Low | digiKam faces, DIY scripts | basic tags + face clustering, weak search |
| Mid (~$100 one-time, local) | Excire Photo AI, Phase Recall, Immich | CLIP semantic text + similar-image search, 1k+ keyword concepts, face naming, dedup/blur, OCR, **XMP round-trip**, GPU speed |
| Top (bundled, cloud+device) | Google / Apple Photos | natural-language + multimodal queries, rich captions, memories, curation, cross-device |

We sit in Low. The year's goal: credible **Mid-tier parity** on search/keywording/faces,
with two things Mid-tier incumbents don't have — a headless server architecture and
published quality metrics per release.

## Non-goals (this year, deliberately)

No cloud sync, no native GUI app, no chat/LLM assistant, no video, no "memories" reels
until search is proven, no model-of-the-month churn (a model ships only if the frozen
eval says it wins).

## Phase 1 — Measurement + semantic search (≈ 2027 Q1) — NOW

The keystone phase: everything later gets verified by it, and search is the market's #1
feature. Nothing here is throwaway — the stage/store abstraction and eval suite are what
Phases 2–4 sit on.

1. **Pipeline stage refactor** — generalize `analysis_cache` into per-stage records keyed
   `(photo, stage, model_version, params)`; scene + face stages move onto it; upgrades
   re-run only the changed stage.
2. **CLIP embeddings** — ViT-B/16 or SigLIP ONNX as a new versioned stage; vectors in
   the album DB.
3. **`search --text "…"` + `find-similar <photo>`** — cosine rank over stored vectors.
4. **Frozen eval suite in CI** — extend `testdata/sample`: curated tag ground truth
   (from freerangestock keywords, hand-cleaned), a ~100-query text set with expected
   photo ids, face pair set from existing portraits. Metrics: tag F1, search recall@10,
   face pairwise F1. Publish the baseline in the repo; every later model swap reports a delta.
5. **Decide the unit of trust** — faces.db vs a renamed central catalog; shared-people-DB
   question gets an answer + ADR, not code.

**Exit criteria:** recall@10 ≥ 60% on the eval query set; tag baseline published;
no-op `analyze` still sub-second at 400 photos; 89+ tests green.

## Phase 2 — Keywording + metadata interop (≈ 2027 Q2)

Excire parity on keywording; XMP makes us consumable by the pro ecosystem.

1. **Concept vocabulary** — ~4k multi-label concepts mined from freerangestock keyword
   frequencies; CLIP prompt-ensemble classifier over Phase-1 vectors.
2. **Description v2** — concept tags replace MobileNetV2 in captions (eval-gated),
   `--min-score` semantics carried over.
3. **EXIF read** — date/GPS/camera into the catalog; `search --after/--before/--place`
   (offline reverse geocode).
4. **XMP sidecar write** — Lightroom-visible keywords behind `--xmp`; round-trip documented.
5. **`dedup`** — perceptual hash + CLIP near-duplicate report (market table stakes,
   nearly free after Phase 1).
6. **Blur/quality score** — cheap per-photo quality column for culling reports.

**Exit criteria:** tag F1 beats the MobileNetV2 baseline by a published margin; keywords
visible in Lightroom Classic; dedup finds all pairs in an injected-clone test.

## Phase 3 — Throughput, captions, face v2 (≈ 2027 Q3)

1. **GPU execution providers** — DirectML/CUDA/CoreML packages behind `--device auto`
   with CPU fallback.
2. **Batch pipeline** — bounded parallel + async decode prefetch; target ≥ 5 photos/s
   including faces.
3. **Dense captions (eval-gated)** — local VLM (SmolVLM / Qwen2.5-VL-3B class ONNX)
   behind `--captions dense`; ships only if the eval shows a caption-quality win.
   Template mode remains the default.
4. **Face v2** — landmark-affine alignment upgrade; confidence-ranked cluster suggestions
   (temporal locality + similarity blend) in review output.
5. **Cross-album identities** — shared people store per the Phase-1 trust decision.

**Exit criteria:** ≥ 5 photos/s on GPU with identical eval outputs vs CPU; same-person
recall@0.45 improves on the face pair set; dense caption delta published either way.

## Phase 4 — Local server + web review (≈ 2027 Q4)

The UX fix no CLI can deliver: humans labeling hundreds of clusters need a grid.

1. **Local server** — ASP.NET Core service over the catalog: search, cluster review,
   labeling, timeline browse APIs. CLI becomes a first-class headless client (NAS parity).
2. **Web review/label UI** — face-crop grid per cluster, one-click name + merge/split,
   suggestion ranking from Phase 3 visible inline.
3. **OCR + text index** — PP-OCR-class ONNX; indexed text joins semantic search
   (signs, screenshots, receipts) and the server search API.
4. **Long-running watcher** — fsnotify-driven incremental ingest replacing cron patterns.

**Exit criteria:** label 100 clusters in < 10 min in-browser (dogfooded on the sample
album); server+CLI feature parity documented; OCR'd text searchable.

## Year-end scoreboard

- Published: search recall@10, tag F1, face pairwise F1, caption delta — four numbers
  each release, from day one's baseline.
- Feature parity with Mid tier on search / keywording / faces / dedup / OCR, plus
  headless architecture and XMP interop they lack or only partially cover.
- Positioning line we can defend: *"Local, scriptable, and you can check our numbers."*

## Risks

| Risk | Mitigation |
|------|------------|
| Eval set is stock-photo-flavored, not family photos | extend face pair set + add personal-style queries; treat 34%-agreement baseline as provisional |
| ONNX GPU EP quirks across vendors | CPU always first-class; GPU opt-in with identical-output eval |
| VLM model size / runtime cost | gated behind flag; template mode default; publish cost/benefit per photo |
| ImageSharp license wall (3.1.x pin, TIFF CVEs) | decode behind `IImageDecoder`; swap cost scoped to one adapter |
| CLIP vocabulary drift | vocabulary + prompts versioned as stage params → automatic re-run on change |
