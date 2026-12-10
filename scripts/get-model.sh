#!/usr/bin/env bash
# Downloads MobileNetV2 (ONNX) and ImageNet labels into models/ (gitignored).
# Both use the ILSVRC-2012 class ordering.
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

echo "done:"
ls -lh models/
