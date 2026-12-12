# Photo Analyzer Design

## Overview
The application scans a user‑specified photo album directory, runs a local image classification model (ONNX MobileNetV2) on each image and outputs a short natural‑language description per file. A face‑recognition stage (SCRFD detect → landmark align → ArcFace embed, see `FaceRecognitionDesign.md`) recognizes enrolled people and appends them to the description. The architecture is deliberately **plug‑in**: you can swap the analyzer for a cloud API, change the description strategy, or add a GUI without touching the core loop.

## Architecture
```
┌───────────────────────────────┐
│          Program (Main)       │   ← Entry point, config + DI bootstrap
├─────────────────────────────────┤
│   ┌───────────────────────┐    │
│   │     IPhotoRepository  │    │    // Load image files from disk
│   └───────────────────────┘    │
│               │                 │
│   ┌───────────────────────┐    │
│   │    IImageAnalyzer    │────┤  // Runs ONNX inference locally
│   └───────────────────────┘    │
│               │                 │
│   ┌───────────────────────┐    │
│   │  IFaceAnalyzer        │────┤  // Detect + align + embed faces (ONNX)
│   └───────────────────────┘    │
│               │                 │
│   ┌───────────────────────┐    │
│   │  IFaceRepository      │────┤  // SQLite store: people/templates/faces
│   └───────────────────────┘    │
│               │                 │
│   ┌───────────────────────┐    │
│   │ IDescriptionGenerator│────┤  // Template‑based sentence
│   └───────────────────────┘    │
│               │                 │
│   ┌───────────────────────┐    │
│   │    IUserInterface     │────┤  // Console / UI abstraction for output
│   └───────────────────────┘    │
└───────────────────────────────┘
```
All components are registered in the .NET **Dependency Injection** container, making unit tests trivial and enabling runtime swapping of implementations.

## Data Models
```csharp
public record ImageAnalysisResult(
    string FilePath,
    IReadOnlyList<Tag> Tags);

public record Tag(string Name, double Confidence);

// Face stage (see FaceRecognitionDesign.md for full semantics)
public sealed record FaceDetection(float X, float Y, float Width, float Height, float Score, float[] Landmarks);
public sealed record FaceWithEmbedding(FaceDetection Face, float[] Embedding);   // 512-d, L2-normalized
public sealed record PersonMatch(string Name, float Similarity);
public sealed record MatchedFace(FaceDetection Face, float[] Embedding, PersonMatch? Match);
```

## Core Flow
1. **Discover images** – `IPhotoRepository` enumerates image files under a root folder.
2. **Analyze** – `LocalOnnxImageAnalyzer` loads the ONNX model, preprocesses each file, runs inference and produces top‑5 tags.
3. **Recognize faces** – `OnnxFaceAnalyzer` letterboxes to 640, `ScrfdFaceDetector` decodes anchors + NMS, each face is aligned via a 5‑point similarity transform (`FaceAlignment`) and embedded by `ArcFaceEmbedder`; `SqliteFaceRepository.Match` compares against enrollment templates (cosine, threshold 0.45). Matches and unknowns are persisted per photo (`ReplacePhotoFaces`). Face‑stage failures degrade gracefully to tags‑only.
4. **Describe** – `SimpleTemplateGenerator` turns the tags into a sentence like *"This photo shows dog (82 %), cat (75 %)…"*, appending a people line like *"With: Alice."* or *"With 2 unrecognized people."*.
5. **Present** – `ConsoleUserInterface` prints the path + description; a GUI can be plugged in by implementing `IUserInterface`.
   With `--sidecars`, a `CompositeUserInterface` also writes the description to a `<image-name>.txt` sidecar file beside each image
   (failures go to stderr only and never land in sidecars).

## Command Line
```
PhotoAnalyzerApp analyze <album-directory> [--sidecars] [--min-score N] [--force]   # default verb
PhotoAnalyzerApp enroll  --person <name> --album <dir> [--face N] <photo...>
PhotoAnalyzerApp search  --person <name> --album <dir>
PhotoAnalyzerApp review  --album <dir> [--limit N]
PhotoAnalyzerApp label   --person <name> --album <dir> --cluster N
```
`--min-score` (default 0.10) drops tags below the confidence floor; the top tag is always kept
so the description is never empty. `--force` re-analyzes everything.
`--face N` (single photo) enrolls the N-th detected face (1-based, by detection score);
a multi-face photo without it fails with a listing of the detected boxes.
`review` groups unmatched faces into clusters (same-person candidates, largest first);
`label --cluster N` names one whole cluster at once, then `analyze` refreshes the descriptions.
Model assets are fetched with `scripts/get-model.sh` into `models/` (gitignored):
MobileNetV2 + insightface buffalo_l (SCRFD `det_10g.onnx` + ArcFace `w600k_r50.onnx`)
+ CLIP ViT-B/16 vision tower (`clip-vit-base-patch16-vision.onnx`, openai weights; the
CLIP tokenizer files ride along for the planned text-query search).
Test portraits for the gated integration tests: `scripts/get-testdata.sh` → `testdata/` (gitignored).
A larger sample album for scale-testing: `scripts/get_sample_dataset.py [count]` → `testdata/sample/`
(freerangestock.com royalty-free photos + `metadata.jsonl` with their titles/keywords/descriptions).
The face database lives at `<album>/faces.db` (gitignored); it also holds the `stage_results`
table — one row per (photo, stage), caching the scene description and the face detections +
embeddings keyed by model version, stage params, file mtime and size — so `analyze` skips each
stage independently for unchanged photos, always recomputes person matching (cheap) from the
cached embeddings, and prunes rows of deleted photos. A legacy single-stage `analysis_cache`
table is migrated to scene-stage rows automatically on first open. A separate `image_embeddings`
table stores the CLIP ViT-B/16 whole-image embedding (512-d, L2-normalized) per photo, keyed the
same way (model version + mtime + size); `analyze` computes it as an independent stage and it is
the substrate for the semantic `search --text` / `find-similar` work (Phase 1).

## Extensibility Points
| Point | What you can change | Example |
|-------|--------------------|---------|
| Analyzer | Cloud API (Azure CV) | swap `LocalOnnxImageAnalyzer` for an Azure wrapper |
| Description strategy | GPT‑like generation | inject a generator that calls OpenAI’s text‑completion |
| UI | WinUI, Blazor | implement `IUserInterface` accordingly |
| Face detector / embedder | Any ONNX model | implement `IFaceDetector` / `IFaceEmbedder` |
| Face store | Server‑side DB | implement `IFaceRepository` |
| Result cache | Different invalidation policy | implement `IAnalysisCache` |

## Testing Strategy
* Unit tests for non‑infrastructure components (`SimpleTemplateGenerator`, `CommandLineOptions`,
  `FaceAlignment`, `FaceMath`, NMS/IoU, `SqliteFaceRepository` against a temp DB).
* `dotnet test PhotoAnalyzerTests/PhotoAnalyzerTests.csproj` — full suite.
* Model‑gated integration tests (`IntegrationTest`, `FacePipelineTests`) locate `models/` and
  `testdata/` by walking up from the test binary and no‑op when assets are absent, so the suite
  is green on machines that have not run the download scripts.

## Folder Layout
```
ImageRecognizer/
├─ PhotoAnalyzerApp/          # CLI app (.csproj)
│  ├─ Program.cs              # verb dispatch + pipeline wiring
│  ├─ CommandLineOptions.cs   # verb grammar + parsing
│  ├─ ModelLocator.cs         # upward models/ resolution
│  ├─ Interfaces/*.cs
│  ├─ Implementations/*.cs
│  └─ Models/*.cs
├─ PhotoAnalyzerTests/        # xUnit test project (.csproj)
├─ scripts/                   # get-model.sh, get-testdata.sh
├─ models/                    # ONNX models (downloaded, gitignored)
├─ testdata/                  # test portraits (downloaded, gitignored)
├─ PhotoAnalyzerDesign.md
└─ FaceRecognitionDesign.md
```
