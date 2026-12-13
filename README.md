# ImageRecognizer
Write alt text, basically. Describe the contents of a picture.

## Prebuilt binaries
Download a release archive (`photoanalyzer-<version>-<rid>.tar.gz` / `.zip` for
linux-x64 and win-x64), extract it, and fetch the ONNX models once:

    scripts/get-model.sh                      # into ./models next to the binary
    PHOTOANALYZER_MODELS=/path/to/models      # ...or point anywhere via env

The app finds models in `$PHOTOANALYZER_MODELS`, `./models` (working directory),
or any ancestor `models/` directory of the binary. Models are not bundled in
release archives.

## Build from source
.NET 10 SDK is required:

    scripts/get-model.sh
    dotnet build PhotoAnalyzerApp -c Release

## Machine-readable output
`search`, `find-similar`, `enroll` and `review` accept `--json` for stable,
versioned (`"Schema": 1`) JSON output suitable for scripting.

## Exit codes
- `0` success
- `1` usage error or unrecoverable failure
- `2` partial failure (analyze/enroll with failed photos, eval baseline regression)
