#!/usr/bin/env bash
# Downloads the ONNX models and tokenizer assets used by PhotoAnalyzer into models/
# (gitignored). Every artifact is pinned to an immutable commit and verified against
# scripts/model-checksums.txt; existing files are re-verified on every run.
#
# Scene labels use the ILSVRC-2012 class ordering.
# Face models: insightface buffalo_l pack (MIT-licensed weights), release tag is immutable.
# CLIP (openai weights) is currently sourced from the xplato HF mirrors; the checksum
# pins exactly what this repo validated. TODO: re-export from openai/CLIP upstream and
# drop the third-party mirror from the trust path.
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p models

hash_cmd() {
  if command -v sha256sum >/dev/null 2>&1; then
    sha256sum -c --status -
  elif command -v shasum >/dev/null 2>&1; then
    shasum -a 256 -c - >/dev/null
  else
    echo "need sha256sum or shasum" >&2; exit 1
  fi
}

verify_file() {
  local file="$1" entry
  entry=$(grep " models/$file\$" scripts/model-checksums.txt) || {
    echo "no checksum entry for models/$file" >&2; exit 1; }
  if ! echo "$entry" | hash_cmd; then
    echo "sha256 MISMATCH for models/$file - delete it to re-download; only update scripts/model-checksums.txt after deliberately accepting a new artifact" >&2
    exit 1
  fi
  echo "verified models/$file"
}

download() {
  local file="$1" url="$2"
  if [ -s "models/$file" ]; then
    verify_file "$file"
  else
    echo "downloading $file..."
    curl -fsSL "$url" -o "models/$file"
    verify_file "$file"
  fi
}

download mobilenetv2-7.onnx "https://github.com/onnx/models/raw/4c46cd00fbdb7cd30b6c1c17ab54f2e1f4f7b177/validated/vision/classification/mobilenet/model/mobilenetv2-7.onnx"
download imagenet_classes.txt "https://raw.githubusercontent.com/pytorch/hub/a6fc887fbbbda0dd37c440bf8a145f1da6707d6b/imagenet_classes.txt"

# CLIP ViT-B/16 (openai weights): standalone vision + text towers for image
# embeddings and text-query search (search --text / find-similar), plus the
# tokenizer assets consumed by ClipBpeTokenizer. config/preprocessor jsons are
# intentionally not downloaded: preprocessing constants are embedded in the
# C# embedders and pinned by the HF-vector tokenizer tests.
download clip-vit-base-patch16-vision.onnx "https://huggingface.co/xplato/clip-vit-base-patch16-vision-onnx/resolve/a118e0583c63cc058b472a49fc7d08c01988ed56/model.onnx"
download clip-vit-base-patch16-text.onnx "https://huggingface.co/xplato/clip-vit-base-patch16-text-onnx/resolve/e17fd7cbd40725d8a4b1177dc6924ce2a9588ef2/model.onnx"
download clip-vocab.json "https://huggingface.co/onnx-community/clip-vit-base-patch16-ONNX/resolve/1c7590e262dd0f1313ae553346b24560cf76210/vocab.json"
download clip-merges.txt "https://huggingface.co/onnx-community/clip-vit-base-patch16-ONNX/resolve/1c7590e262dd0f1313ae553346b24560cf76210/merges.txt"

# Face recognition: extract only the two models we use from the buffalo_l zip.
if [ -s models/det_10g.onnx ] && [ -s models/w600k_r50.onnx ]; then
  echo "face models already present, skipping download"
else
  zip=$(mktemp /tmp/buffalo_l.XXXXXX.zip)
  trap 'rm -f "$zip"' EXIT
  echo "downloading buffalo_l.zip (~288 MB)..."
  curl -fsSL "https://github.com/deepinsight/insightface/releases/download/v0.7/buffalo_l.zip" -o "$zip"
  echo "extracting face models..."
  python3 - "$zip" models <<'PY'
import sys, zipfile, shutil, os
zip_path, out = sys.argv[1], sys.argv[2]
wanted = {"det_10g.onnx", "w600k_r50.onnx"}
with zipfile.ZipFile(zip_path) as z:
    for name in z.namelist():
        base = os.path.basename(name)
        if base in wanted:
            with z.open(name) as src, open(os.path.join(out, base), "wb") as dst:
                shutil.copyfileobj(src, dst)
            print("extracted", base)
missing = wanted - {os.path.basename(f) for f in os.listdir(out) if os.path.basename(f) in wanted}
if missing:
    sys.exit(f"missing from zip: {missing}")
PY
fi
verify_file det_10g.onnx
verify_file w600k_r50.onnx

echo "done:"
ls -lh models/
