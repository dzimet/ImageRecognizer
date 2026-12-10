# Photo Analyzer Design

## Overview
The application scans a user‑specified photo album directory, runs a local image classification model (ONNX MobileNetV2) on each image and outputs a short natural‑language description per file. The architecture is deliberately **plug‑in**: you can swap the analyzer for a cloud API, change the description strategy, or add a GUI without touching the core loop.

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
```

## Core Flow
1. **Discover images** – `IPhotoRepository` enumerates image files under a root folder.
2. **Analyze** – `LocalOnnxImageAnalyzer` loads the ONNX model, preprocesses each file, runs inference and produces top‑5 tags.
3. **Describe** – `SimpleTemplateGenerator` turns the tags into a sentence like *"This photo shows dog (82 %), cat (75 %)…"*.
4. **Present** – `ConsoleUserInterface` prints the path + description; a GUI can be plugged in by implementing `IUserInterface`.
   With `--sidecars`, a `CompositeUserInterface` also writes the description to a `<image-name>.txt` sidecar file beside each image
   (failures go to stderr only and never land in sidecars).

## Command Line
```
Usage: PhotoAnalyzerApp <album-directory> [--sidecars]
```
Model assets are fetched with `scripts/get-model.sh` into `models/` (gitignored).

## Extensibility Points
| Point | What you can change | Example |
|-------|--------------------|---------|
| Analyzer | Cloud API (Azure CV) | swap `LocalOnnxImageAnalyzer` for an Azure wrapper |
| Description strategy | GPT‑like generation | inject a generator that calls OpenAI’s text‑completion |
| UI | WinUI, Blazor | implement `IUserInterface` accordingly |

## Testing Strategy
* Unit tests for non‑infrastructure components (`SimpleTemplateGenerator`, `ConsoleUserInterface`).
* Integration test that builds the whole project and runs `dotnet test`.
* Analyzer integration can be skipped or marked `[Fact(Skip = "Requires ONNX model")].`

## Folder Layout
```
PhotoAnalyzer/
├─ src/               # Main application (.csproj)
│  ├─ Program.cs
│  ├─ App.cs
│  ├─ Interfaces/*.cs
│  └─ Implementations/*.cs
├─ Tests/             # xUnit test project (.csproj)
└─ Models/            # ONNX model & ImageNet labels (to be downloaded)
```
