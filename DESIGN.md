# Design

A local, offline photo analysis CLI. It generates descriptions and keyword tags,
detects and clusters faces, computes perceptual hashes and semantic embeddings,
and writes results back as XMP sidecars — with no cloud dependency and no
original files modified.

## Pipeline

`analyze` enumerates an album and runs each photo through independent, cached
stages. Each stage records its model/version and the source `mtime`+size, so an
unchanged photo is skipped on the next run.

1. **Decode** — read pixels into a normalized bitmap.
2. **EXIF/GPS** — capture capture-date and location for filtering.
3. **Scene tagging** — MobileNetV2 (ImageNet classes) produce base tags; a CLIP
   concept layer (`ClipConceptTagger`) scores a curated vocabulary against a CLIP
   image+text embedding pair and ranks richer tags.
4. **Description** — a template generator composes a sentence from the top tags.
5. **Faces** — SCRFD detection + ArcFace embeddings; embeddings are clustered into
   "people" that can be labeled and re-matched.
6. **Perceptual hash** — pHash for near-duplicate detection (`dedup`).
7. **Sharpness** — blur score for audit (`audit --blur`).
8. **CLIP embedding** — image vector for `search --text` and `find-similar`.

Every stage logs-and-skips (never crashes the run) when its model or input is
unavailable.

## Components

- **Decoder** — ImageSharp for common formats; HEIC/AVIF and camera RAW are
  resolved to decodable pixels through a format shim (see *Formats*).
- **Scene model** — MobileNetV2 ONNX with ILSVRC-2012 class ordering.
- **CLIP** — ViT-B/16 vision + text towers (separate ONNX graphs) with a BPE
  tokenizer; powers concept tags, text search, and similarity.
- **Faces** — SCRFD (`det_10g`) detector and ArcFace (`w600k_r50`) embedder;
  album-local clustering with an optional shared people catalog.
- **People catalog** — a per-user SQLite store that makes identity portable
  across albums (import / re-path / cross-album matching).

## Formats

- **Native** (ImageSharp): JPEG, PNG, BMP, GIF, WebP.
- **HEIC / HEIF / AVIF**: decoded via an optional `ffmpeg` bridge to a cached
  temp JPEG; if `ffmpeg` is absent those files log-and-skip.
- **Camera RAW** (CR2/NEF/ARW/DNG/RW2/ORF): the embedded JPEG preview is
  extracted in-house (TIFF/EXIF walk) and fed through the pipeline; no demosaic.
- **Plain `.tif`/`.tiff`** are deliberately unsupported (see ADR-0002/0003).

The `ImageByteResolver` is the single choke point that maps any photo path to a
decodable path, so all stages share one decode strategy.

## Storage

- `faces.db` (per album, SQLite): stage cache, face embeddings, clusters, photo
  metadata, image embeddings.
- `people.db` (per user, optional): the shared people catalog.
- XMP sidecars (optional, `--xmp`): tags/captions written next to each photo for
  DAM tools like Lightroom.

Original files are never modified.

## Models

ONNX artifacts are pinned by URL + SHA256 and are not bundled. On the first model
run the app fetches them into a per-user cache (or `$PHOTOANALYZER_MODELS`),
verifying every download against its checksum before use. `scripts/get-model.sh`
fetches the same pinned set manually. See `README.md`.

## Evaluation

A frozen eval suite (`eval/`) measures tag hit rate, text recall@k, and face-pair
F1 against a labeled sample album, with a `--baseline` regression gate. Numbers
come from that harness, not ad-hoc runs.

## Design decisions

Non-obvious technical choices are recorded as Architecture Decision Records in
`docs/adr/`.
