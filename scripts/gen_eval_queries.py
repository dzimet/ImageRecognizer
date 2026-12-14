#!/usr/bin/env python3
"""Generates the frozen text-search evaluation suite from testdata/sample/metadata.jsonl.

The suite is versioned (v1) and committed at eval/queries-v1.jsonl. Regenerating
requires a deliberate decision; the CI eval reads the frozen file, never this script.

Query families (100 total, deterministic — same input metadata yields the same file):
  title   20  photo title used verbatim; expected = that photo only
  keyword 30  one keyword shared by 2..20 photos; expected = all photos carrying it
  combo   30  two keywords co-occurring on a photo; expected = photos carrying BOTH
  rare    20  keyword unique to a single photo; expected = that photo

Ground truth is the reference-photograph keyword/title metadata itself: noisy, but frozen
and external to every model we ship.
"""

import json
import math
import os
import sys

STOP = {
    "beauty", "nature", "background", "abstract", "design", "summer", "winter",
    "spring", "autumn", "fall", "vintage", "color", "colorful", "old", "new",
    "young", "small", "large", "big", "nice", "beautiful", "outdoor", "outdoors",
    "indoor", "indoors", "close up", "close-up", "closeup", "isolated", "image",
    "photo", "picture", "shot", "scene", "view", "detail", "texture", "pattern",
    "lifestyle", "concept", "business", "people", "person", "woman", "man",
    "one", "two", "three", "the", "and", "with", "white background",
}


def normalize_kw(raw):
    kw = " ".join(raw.strip().lower().split())
    return kw if len(kw) >= 4 and kw not in STOP and not kw.isdigit() else None


def load_metadata(path):
    photos = []
    with open(path, encoding="utf-8") as fh:
        for line in fh:
            if not line.strip():
                continue
            rec = json.loads(line)
            kws = []
            for raw in rec.get("keywords", "").split(","):
                kw = normalize_kw(raw)
                if kw and kw not in kws:
                    kws.append(kw)
            photos.append({"file": rec["file"], "title": rec.get("title", "").strip(),
                           "kws": sorted(kws)})
    return sorted(photos, key=lambda p: p["file"])


def build_queries(photos):
    index = {}
    for photo in photos:
        for kw in photo["kws"]:
            index.setdefault(kw, []).append(photo["file"])

    queries = []

    def add(family, query, expected):
        queries.append({"id": f"{family[0].upper()}{len(queries) + 1}",
                        "family": family, "query": query, "expected": sorted(set(expected))})

    for photo in photos[:20]:
        if photo["title"]:
            add("title", photo["title"], [photo["file"]])

    candidates = sorted(kw for kw, files in index.items() if 2 <= len(files) <= 20)
    step = max(1, math.ceil(len(candidates) / 30))
    for kw in candidates[::step][:30]:
        add("keyword", kw, index[kw])

    seen_pairs = set()
    combos = []
    for photo in photos:
        kws = photo["kws"]
        for i in range(len(kws)):
            for j in range(i + 1, len(kws)):
                pair = (kws[i], kws[j])
                if pair in seen_pairs:
                    continue
                both = sorted(set(index[kws[i]]) & set(index[kws[j]]))
                if 2 <= len(both) <= 10:
                    seen_pairs.add(pair)
                    combos.append((pair, both))
    for (kw1, kw2), both in combos[:30]:
        add("combo", f"{kw1} {kw2}", both)

    rare = sorted(kw for kw, files in index.items() if len(files) == 1)
    for kw in rare[:20]:
        add("rare", kw, index[kw])

    return queries


def main():
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    metadata = sys.argv[1] if len(sys.argv) > 1 else os.path.join(root, "testdata", "sample", "metadata.jsonl")
    out = sys.argv[2] if len(sys.argv) > 2 else os.path.join(root, "eval", "queries-v1.jsonl")

    photos = load_metadata(metadata)
    queries = build_queries(photos)

    os.makedirs(os.path.dirname(out), exist_ok=True)
    with open(out, "w", encoding="utf-8") as fh:
        for q in queries:
            fh.write(json.dumps(q, ensure_ascii=False, sort_keys=True) + "\n")

    by_family = {}
    for q in queries:
        by_family[q["family"]] = by_family.get(q["family"], 0) + 1
    print(f"wrote {len(queries)} queries to {out}: {by_family}")


if __name__ == "__main__":
    main()
