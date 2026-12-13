#!/usr/bin/env bash
# Materializes the COCO anchor corpus: 500 fixed val2017 images (ids derived from
# eval/coco-anchor-queries.jsonl) into testdata/coco-anchor/ for the external
# anchor eval. Downloads both COCO zips once (816 MB + 253 MB), verifies them
# against scripts/anchor-checksums.txt, extracts just the anchor images, drops
# the zips. Re-runs are no-ops.
set -euo pipefail
cd "$(dirname "$0")/.."
DEST=testdata/coco-anchor
CACHE=/tmp/coco-zips

if [ -d "$DEST" ] && [ "$(ls "$DEST"/*.jpg 2>/dev/null | wc -l)" -eq 500 ]; then
  echo "$DEST already complete, skipping"; exit 0
fi

mkdir -p "$CACHE" "$DEST"
fetch_pinned() {
  local name="$1" url="$2"
  local want
  want=$(grep " $name\$" scripts/anchor-checksums.txt | cut -d' ' -f1)
  [ -n "$want" ] || { echo "no checksum pin for $name" >&2; exit 1; }
  for attempt in 1 2 3; do
    if [ -s "$CACHE/$name" ] && sha256sum "$CACHE/$name" | grep -q "^$want"; then
      return 0
    fi
    echo "downloading $name (attempt $attempt)..."
    curl -fsSL --retry 2 -o "$CACHE/$name" "$url" || sleep 30
  done
  sha256sum "$CACHE/$name" | grep -q "^$want" || { echo "checksum mismatch for $name" >&2; exit 1; }
}

fetch_pinned annotations_trainval2017.zip http://images.cocodataset.org/annotations/annotations_trainval2017.zip
fetch_pinned val2017.zip http://images.cocodataset.org/zips/val2017.zip

python3 - << 'PY'
import json, zipfile, os, re
ids = set()
for line in open('eval/coco-anchor-queries.jsonl'):
    for f in json.loads(line)['expected']:
        ids.add(f)
assert len(ids) == 500, f'expected 500 anchor ids, got {len(ids)}'
with zipfile.ZipFile('/tmp/coco-zips/val2017.zip') as z:
    members = set(z.namelist())
    for name in sorted(ids):
        member = f'val2017/{name}'
        assert member in members, f'{member} missing from val2017.zip'
        with z.open(member) as src, open(os.path.join('testdata/coco-anchor', name), 'wb') as dst:
            dst.write(src.read())
print(f'extracted {len(ids)} anchor images')
PY
rm -f "$CACHE/val2017.zip" "$CACHE/annotations_trainval2017.zip"
echo "done: $DEST"
