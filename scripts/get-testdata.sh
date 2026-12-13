#!/usr/bin/env bash
# Downloads public-domain test portraits into testdata/faces/ (gitignored) for the
# gated face-recognition integration test. Same person: Linus Torvalds (event photos,
# verified pairwise cosine 0.59-0.78 with insightface buffalo_l; linus_crowd has 4
# faces, Linus is the largest). Different person: Grace Hopper (US Navy group photo,
# cosine <= 0.10 vs Linus).
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p testdata/faces

fetch() {
  local out="$1" title="$2"
  if [ -s "testdata/faces/$out" ]; then
    echo "testdata/faces/$out already present, skipping"
  else
    echo "downloading $out..."
    local path
    path=$(python3 -c 'import urllib.parse,sys; print(urllib.parse.quote(sys.argv[1]))' "${title#File:}")
    curl -fsSL -A "PhotoAnalyzer-testdata/1.0 (https://github.com/dzimet/ImageRecognizer; dev@test.local)" \
      "https://commons.wikimedia.org/wiki/Special:FilePath/${path}?width=900" \
      -o "testdata/faces/$out"
    head -c 3 "testdata/faces/$out" | od -An -tx1 | grep -qi 'ff d8 ff' \
      || { rm -f "testdata/faces/$out"; echo "ERROR: $out is not a JPEG" >&2; exit 1; }
  fi
}

fetch linus_a.jpg "File:Linus Torvalds.jpeg"
fetch linus_b.jpg "File:Linus Torvalds lks08 (cropped).jpg"
fetch linus_crowd.jpg "File:Linus Torvalds, 2002, Australian Linux conference.jpg"
fetch hopper.jpg "File:428-GX-USN 1157762 (25700694682).jpg"
fetch hopper_b.jpg "File:Commodore Grace M. Hopper, USN (covered) head and shoulders crop.jpg"
fetch hopper_c.jpg "File:Grace Hopper.jpg"
fetch linus_d.jpg "File:Linus Torvalds - Linuxcon2011.jpg"
fetch linus_e.jpg "File:Linus Torvalds talking.jpeg"
fetch knuth_a.jpg "File:Donald Knuth, CHM 2011.jpg"
fetch knuth_b.jpg "File:Donald Knuth DSC00624.jpg"

echo "done:"
ls -lh testdata/faces/
