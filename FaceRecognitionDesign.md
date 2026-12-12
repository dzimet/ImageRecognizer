# Face Recognition Design

## Purpose
Identify *known* people in family photos — "show me every photo of Alice" — while keeping
all biometric data on the local machine.

## Pipeline
Face recognition is three separate concerns, each behind its own interface (same plug-in
pattern as `IImageDecoder`):

```
IFaceDetector   image bytes → face bounding boxes (+ detection score)
IFaceEmbedder   face crop → 512-d float vector (identity signature)
IFaceRepository enroll / query: per-person templates + photo→face matches (SQLite)
```

Flow in `analyze`: decode image → detect faces → for each face, crop & embed →
cosine-similarity match against enrolled templates → accept if sim ≥ threshold,
else "unrecognized".

## Models (ONNX, via the existing OnnxRuntime dependency)
| Role | Model | Size | Notes |
|------|-------|------|-------|
| Detection | SCRFD (`det_10g.onnx`) | ~17 MB | CPU-fast; input 640×640 BGR |
| Embedding | ArcFace (`w600k_r50.onnx`) | ~166 MB | insightface `buffalo_l` pack, MIT weights |

Downloaded by `scripts/get-model.sh` into gitignored `models/`. Weights licensing was
checked deliberately: research-only packs (VGGFace-derived FaceNet variants) were rejected.

## Matching
- Cosine similarity on L2-normalized 512-d vectors, threshold 0.45 (insightface default).
- **One template per enrollment photo**, not a single mean vector: kids age, haircuts
  happen, angles vary; the max-over-templates match handles this far better.
- Below threshold → face is stored *unmatched* for later review, never guessed.
- Measured on Wikimedia test portraits (`scripts/get-testdata.sh`): ordinary same-person
  event photos score 0.59–0.78 across years/angles; different-person ≤ 0.10. Stylized
  art portraits of the same person can score ~0.27 — the insightface reference scores the
  same, so this is model behavior; expect misses on heavily stylized photos.

## Storage — SQLite (`Microsoft.Data.Sqlite`), `<album>/faces.db`
```
people(id, name UNIQUE)
templates(person_id, embedding BLOB, source_path)     -- one row per enrollment photo
faces(photo_path, x, y, w, h, det_score, embedding BLOB, person_id NULL, similarity,
      cluster_id NULL)
stage_results(photo_path, stage, model_version, params_hash, last_write_ticks, length,
      result TEXT)   -- PK (photo_path, stage); stage ∈ {scene, faces}
```
SQLite rather than per-image sidecars because the core query is *"all photos of X"* across
the whole album. `stage_results` decouples the scene-description and face-detection stages:
each is recomputed only when the photo, its model version, or the stage params change, and
the `faces` rows / people line are re-derived from the cached embeddings on every `analyze`.
recomputed only when the photo, its model version, or the stage params change, and the
`faces` rows / people line are re-derived from the cached embeddings on every `analyze`.
`person_id`/`similarity` in `faces` are the current template match (always fresh);
`cluster_id` groups unmatched faces that look like the same person
(greedy single-linkage cosine over stored embeddings; a cluster's id is its lowest face
id, so ids are stable until the face rows change); it is rebuilt by `Recluster` at the
end of `analyze` and before `review`/`label`. Older `faces.db` files gain the column via
`ALTER TABLE` on open; a legacy `analysis_cache` table is folded into `stage_results`
scene rows (people line stripped, so it re-derives fresh) on open.
Sidecar `.txt` descriptions stay and gain a people line:
`This photo shows beach (99%). With: Alice, Bob.` / `With 1 unrecognized person.`

## CLI
```
PhotoAnalyzerApp analyze <album> [--sidecars] [--min-score N] [--force]
PhotoAnalyzerApp enroll  --person "Alice" --album <dir> [--face N] <photo...>
PhotoAnalyzerApp search  --person Alice --album <dir>                # matching photos
PhotoAnalyzerApp review  --album <dir> [--limit N]                      # unknown face clusters + candidates
PhotoAnalyzerApp label   --person "Alice" --album <dir> --cluster N     # name a whole cluster
```
`analyze` is the default verb (bare `<album>` implies it). Multi-face photos need
`--face N` (1-based, ordered by detection score); without it `enroll` fails with a
listing of the detected boxes so you can pick. `review` groups unmatched faces into
clusters (largest first, capped by `--limit`); `label` enrolls one template per cluster
member (source_path `<photo>#face<id>` keeps it idempotent) and re-matches all unmatched
faces against the new templates — matching is recomputed on every `analyze` from cached
face detections/embeddings, so the next `analyze` refreshes people lines without re-running
the models. Face rows and cached stage results for
photos deleted from the album are pruned at the start of each `analyze`; enrollment templates
survive photo deletion (identities are removed only via the repository's `DeletePerson`).

## Phasing
1. **MVP — DONE** — detector + embedder + `enroll`/`analyze`/`search`; 5-point landmark
   similarity-align (done first pass, no need for the planned loose crop); SQLite store;
   people line in descriptions.
2. **Review loop — DONE** — `review` surfaces unknowns with ranked candidate suggestions
   to grow the enrollment set incrementally.
3. **Cluster-based review — DONE** — unknown faces are clustered; `label --cluster N`
    names each cluster once instead of each photo (the right shape for 10k-photo albums).
4. **Later** — landmark-based affine alignment
    (may motivate the ImageSharp→SkiaSharp swap); batch parallelism.

## Privacy stance
- Nothing leaves the machine: local ONNX inference, local SQLite.
- `faces.db` is **biometric data**: gitignored, and should be excluded from cloud-synced
  backups the user doesn't fully control. Deletion support: un-enroll a person deletes all
  their templates and un-matches their faces.

## Known risks / mitigations
| Risk | Mitigation |
|------|-----------|
| Threshold tuning on family photos | `review` loop; per-photo templates; default from insightface |
| Small faces in group shots | SCRFD detects down to ~32 px; document album-quality caveats |
| Model weight licensing | MIT-only models; documented in `get-model.sh` |
| Embeddings drift across model upgrades | `model_version` column; re-run `analyze` to recompute |
