#!/usr/bin/env bash
# Downloads scene-classification (MobileNetV2) and face-recognition (SCRFD + ArcFace)
# ONNX models plus ImageNet labels into models/ (gitignored).
# Scene labels use the ILSVRC-2012 class ordering.
# Face models: insightface buffalo_l pack (MIT-licensed weights).
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p models

download() {
  local file="$1" url="$2"
  if [ -s "models/$file" ]; then
    echo "models/$file already present, skipping"
  else
    echo "downloading $file..."
    curl -fsSL "$url" -o "models/$file"
  fi
}

download mobilenetv2-7.onnx "https://github.com/onnx/models/raw/main/validated/vision/classification/mobilenet/model/mobilenetv2-7.onnx"
download imagenet_classes.txt "https://raw.githubusercontent.com/pytorch/hub/master/imagenet_classes.txt"

# CLIP ViT-B/16 (openai weights): standalone vision + text towers for image
# embeddings and text-query search (search --text / find-similar).
download clip-vit-base-patch16-vision.onnx "https://huggingface.co/xplato/clip-vit-base-patch16-vision-onnx/resolve/main/model.onnx"
download clip-vit-base-patch16-text.onnx "https://huggingface.co/xplato/clip-vit-base-patch16-text-onnx/resolve/main/model.onnx"
download clip-vocab.json "https://huggingface.co/onnx-community/clip-vit-base-patch16-ONNX/resolve/main/vocab.json"
download clip-merges.txt "https://huggingface.co/onnx-community/clip-vit-base-patch16-ONNX/resolve/main/merges.txt"
download clip-config.json "https://huggingface.co/onnx-community/clip-vit-base-patch16-ONNX/resolve/main/config.json"
download clip-preprocessor_config.json "https://huggingface.co/onnx-community/clip-vit-base-patch16-ONNX/resolve/main/preprocessor_config.json"

# Face recognition: extract only the two models we use from the buffalo_l zip.
if [ -s models/det_10g.onnx ] && [ -s models/w600k_r50.onnx ]; then
  echo "face models already present, skipping"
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

echo "done:"
ls -lh models/
