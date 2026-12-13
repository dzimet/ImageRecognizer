# ADR-0002: HEIC via optional ffmpeg bridge; RAW via embedded-preview extraction

Date: 2026-12 — Status: **accepted** (P1-9 decision)

## Context

`FilePhotoRepository.SupportedExtensions` is `.jpg/.jpeg/.png/.bmp/.gif/.webp` —
JPEG-centric. iPhone photos default to HEIC; enthusiast cameras produce TIFF-based
RAW (CR2/NEF/ARW/DNG) whose meaningful pixel data for *this* app is the embedded
JPEG preview. A decision on format coverage was required before corpora/users grow.

Spiked facts (verified this session, ImageSharp 3.1.12 = our pinned version):

- `Image.Load` throws `UnknownImageFormatException` on a real HEIC (no HEIF
  decoder in the free line).
- **ImageSharp 4.x added HEIF decode but is now license-gated at build time**
  (`sixlabors.lic` required; commercial pricing). Not viable for this project.
- 3.1.12 is the **last free 3.1.x** and carries 24 known NU190x advisories
  (several high). There is no free upgrade; documented risk acceptance follows
  in BACKLOG.
- 3.1.12 ships a TIFF decoder (not usable for RAW directly: previews hide in
  MakerNote/IFD1 private tags).

## Decision

1. **HEIC/HEIF/AVIF: bridge, don't decode.** Probe `PATH` for `ffmpeg` at
   startup; when present, transcode such files to a temp JPEG
   (`ffmpeg -i in.heic -vf scale=... out.jpg -y`) and feed the normal pipeline.
   When absent: log-and-skip with an actionable message, never a crash.
   Rationale: ffmpeg is ubiquitous on our users' machines, LGPL and shippable
   *without bundling*; keeps the binary 18 MB and avoids libheif native
   dependency + AOT risk. Graceful absence is the honest default.
2. **TIFF-based RAW: extract the embedded JPEG preview in-house.** A small
   (~150 LOC, no dependencies) EXIF/TIFF walker that pulls the largest embedded
   JPEG (IFD1 `JPEGInterchangeFormat` or MakerNote large-preview) and feeds the
   normal pipeline. **Explicitly rejected: native demosaicing** — models see
   ≤512 px inputs; a full preview is already far above model resolution, so
   demosaic buys zero signal for real cost (libraw P/Invoke, AOT risk).
   Extraction failure → log-and-skip.
3. **Order**: ffmpeg bridge first (one small helper, covers the mainstream
   iPhone case); RAW preview extractor second (filed as its own story).

## Consequences

- New files enter the pipeline with the *container-converted* bytes; original
  files are never modified or moved (analysis-side temp only).
- `face_path`/photo keys still reference the original file — conversion is
  transparent to ground truth and eval.
- Users without ffmpeg see HEIC photos listed as skipped (visible in `analyze`
  partial-failure count), not silently ignored.
- The 3.1.12 vulnerability posture (no free fix) needs an explicit risk-
  acceptance note + periodic re-audit (BACKLOG); mitigation today: desktop
  app, local trusted files, no server attack surface.
