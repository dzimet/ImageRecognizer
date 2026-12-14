# ImageRecognizer
[![CI](https://github.com/dzimet/ImageRecognizer/actions/workflows/ci.yml/badge.svg)](https://github.com/dzimet/ImageRecognizer/actions/workflows/ci.yml)

Write alt text, basically. Describe the contents of a picture.

## Architecture

Pipeline, components, formats, and storage are described in
[`DESIGN.md`](DESIGN.md); non-obvious technical decisions are recorded in
[`docs/adr/`](docs/adr/).

## Prebuilt binaries
Download a release archive (`photoanalyzer-<version>-<rid>.tar.gz` / `.zip` for
linux-x64 and win-x64) and extract it. Models are **fetched automatically on the
first `analyze`/`enroll`/`search`/`find-similar`/`eval` run** (see below), so the
release binary is usable out of the box. To pre-seed or relocate models instead:

    scripts/get-model.sh                      # into ./models next to the binary
    PHOTOANALYZER_MODELS=/path/to/models      # ...or point anywhere via env

The app finds models in `$PHOTOANALYZER_MODELS`, the per-user cache
(`<LocalAppData>/photoanalyzer/models`), `./models` (working directory), or any
ancestor `models/` directory of the binary. Models are not bundled in archives.

## First-run model download
When a model is missing, `analyze` (and the other model verbs) download the full
pinned set (~860 MB) on first run, into `$PHOTOANALYZER_MODELS` if set else the
per-user cache dir, then run normally. Every artifact is verified against the
SHA256 pins in `scripts/model-checksums.txt` before use; downloads are resumable
(HTTP Range) and a disk-space check runs first. Set `PHOTOANALYZER_NO_DOWNLOAD=1`
to keep the tool fully offline — model-dependent stages then log-and-skip instead
of fetching. URLs/versions are the same immutable pins `scripts/get-model.sh` uses.

## Build from source
.NET 10 SDK is required:

    scripts/get-model.sh
    dotnet build PhotoAnalyzerApp -c Release

Restore prints open NU190x advisories for ImageSharp 3.1.12 (last free
version); the decision and threat model are documented in
`docs/adr/0003-dependency-risk-acceptance.md`.

## Concept tags
Descriptions use a ~4k-concept vocabulary (`assets/concepts-v1.txt`, mined
from reference-photograph keywords) scored by CLIP prompt-ensemble cosine — enabled
automatically whenever the CLIP model is present (MobileNetV2 remains the
fallback). The concept vocabulary embeddings build once per album (~4 min,
cached in `faces.db`). Tag floor: `--min-score` (default 0.30) maps to the
tuned cosine floor. Measured on the 400-photo sample: keyword hit rate
0.973 (precision 0.610) vs 0.250/0.165 on MobileNetV2 — that 0.973 is a
same-source upper bound; on a vocabulary built from a **disjoint** photo
set (P2-8, `eval/README.md`) it is 0.843–0.858 hit / 0.373–0.424 precision,
still 2.6–2.9x MobileNetV2. Alternative vocabularies are selectable via
`PHOTOANALYZER_CONCEPTS=<file>`.

## XMP sidecars

`analyze --xmp` writes a standards-based `.xmp` sidecar next to each photo
(dc:subject keyword Bag from the concept tags + matched person names,
dc:description caption, xmp:CreatorTool) so Lightroom / Capture One /
digiKam can import keywords and alt text with **Import sidecar metadata**.
Writes are content-compared, so re-runs touch nothing. Existing sidecars are
**merged, not clobbered**: keywords you added by hand (or in Lightroom) are
kept, new generated tags are appended, and a hand-edited `dc:description`
wins over the generated caption. `--force` overwrites instead of merging.
Note that we replace the whole packet, so XMP properties written by other
tools beyond keywords/description do not survive. This complements
`--write-sidecars` (plain `.txt` captions); both can be enabled together.

## Blur / sharpness audit
`analyze` records a Laplacian-variance sharpness score per photo (higher is
sharper; sample albums typically median ~400-500). List the blurriest:

    PhotoAnalyzerApp audit --album <dir> --blur [--threshold 120] [--limit N] [--json]

Existing albums re-scan once after upgrading so scores get backfilled.

## Near-duplicate detection
`dedup` groups visually similar photos using a perceptual hash (dHash) plus
CLIP embeddings. The default thresholds suit burst/clone cleanup:

    PhotoAnalyzerApp dedup --album <dir> [--max-distance N] [--json]

Groups are printed with the worst intra-group hash distance and best CLIP
similarity, so borderline groups can be judged at a glance.

## Semantic search
`search --text` and `find-similar` rank by CLIP embedding similarity.
Queries are concept-expanded before embedding: the raw text vector is
max-score-fused with a vocabulary-expanded variant (nearest concepts from
`assets/concepts-v1.txt`), lifting text recall@10 from 0.596 to 0.620 on
the frozen eval set — and the lift holds (0.631–0.641) under source-independent
vocabularies, so query expansion generalizes. Expansion silently falls back
to the raw query when the concept cache is not present;
`eval --query-mode raw|mean|max|word|concept|conceptmax`
re-runs the A/B.

## Date & place search
`analyze` extracts EXIF (taken-at, GPS, camera) into `<album>/faces.db`.
`search` then filters any mode — `--person`, `--text`, or metadata-only:

    PhotoAnalyzerApp search --album <dir> --after 2020-01-01 --before 2020-12-31
    PhotoAnalyzerApp search --album <dir> --place "Lisbon, Portugal"
    PhotoAnalyzerApp search --album <dir> --text "sunset" --after 2019-06-01

`--place` matches photos whose GPS is within ~300 km of a town in the bundled
offline gazetteer (`assets/places.csv`, ~180 cities; extend by editing the CSV).

## People catalog
Per ADR-0001, identities (names + templates-of-record) live in one central
catalog, `~/.local/share/photoanalyzer/people.db`, shared across albums;
detections and match state stay album-local in `<album>/faces.db`. Pass
`--people-db <path>` (or set `PHOTOANALYZER_PEOPLE_DB`) to `analyze`,
`enroll`, `label` and `review` to match/label against the catalog:

    PhotoAnalyzerApp enroll --person "Alice" --album <dir> --people-db <path> photo.jpg
    PhotoAnalyzerApp review --album <dir> --people-db <path>

Without it those verbs keep working purely against the album's own
`faces.db`, so albums stay portable. To adopt a previously-labeled album:

    PhotoAnalyzerApp people-import --album <dir> --people-db <path>

It is idempotent (re-enrollment by provenance replaces, never duplicates).
When an album directory moves, re-point both stores in one step (cache keys
survive — no re-embedding):

    PhotoAnalyzerApp people-repath --people-db <path> --from <old> --to <new> [--album <new>]

## HEIC / AVIF
Per ADR-0002, `.heic/.heif/.avif` are decoded through **ffmpeg** rather than a
built-in decoder (ImageSharp 3.x has no free HEIF path). The app probes `PATH`
once: when ffmpeg is present it transcodes to a cached temp JPEG (originals are
never modified) and runs the normal pipeline; when it is absent those files
log-and-skip with an install hint and count as `analyze` failures, never a
crash. Install ffmpeg (`apt install ffmpeg` / `brew install ffmpeg`) to enable
iPhone-library analysis. Note: the bridge is for **pixels** — ffmpeg does not
reliably carry EXIF/GPS into the temp JPEG, so HEIC photos get descriptions,
tags, faces and similarity search, but `--after`/`--place` date/place filtering
may not work (a dedicated HEIF EXIF reader is not yet implemented).

## Camera RAW
Per ADR-0002, TIFF-based RAW (`.cr2/.nef/.arw/.dng/.rw2/.orf`) is handled by
extracting the **embedded JPEG preview** the camera already writes, in-house —
no demosaic (the models see ≤512px, so the preview is all that is needed) and no
native-lib dependency. A small TIFF/EXIF walker follows the IFD chain to the
`JPEGInterchangeFormat`/`Length` preview (IFD0 or IFD1), accepts single-strip
JPEG, honours both byte orders, bounds-checks every declared offset/length, and
falls back to an SOI→EOI marker scan. The extracted JPEG feeds the normal
pipeline, so RAW photos get the same tags, faces, sharpness, perceptual hash and
CLIP similarity as JPEGs. Files with no recoverable preview log-and-skip with an
actionable message rather than crashing. Plain `.tif`/`.tiff` stay **excluded**
(ImageSharp 3.1.12 has an unpatched BigTIFF DoS); the RAW path never reaches
that decoder. As with the ffmpeg bridge, EXIF/GPS come from the preview JPEG,
so `--after`/`--place` filtering is not guaranteed for RAW.

## Machine-readable output
`search`, `find-similar`, `enroll` and `review` accept `--json` for stable,
versioned (`"Schema": 1`) JSON output suitable for scripting.

## Exit codes
- `0` success
- `1` usage error or unrecoverable failure
- `2` partial failure (analyze/enroll with failed photos, eval baseline regression)
