#!/usr/bin/env python3
"""Build assets/concepts-v1.txt: the concept vocabulary for the CLIP
multi-label tag classifier (P2-1).

Source: reference-photograph keyword metadata (testdata/sample/metadata.jsonl).
Normalization: lowercase, whitespace collapse, drop numeric/punct-only and
>32-char entries, merge plurals into a more frequent singular.

Usage: scripts/build_concept_vocab.py [metadata.jsonl ...] > assets/concepts-v1.txt
"""
import collections
import json
import re
import sys

SOURCES = sys.argv[1:] or ["testdata/sample/metadata.jsonl"]
MAX_LEN = 32


def normalize(raw: str) -> str:
    return re.sub(r"\s+", " ", raw.strip().lower())


def keep(word: str) -> bool:
    return bool(word) and len(word) <= MAX_LEN and not re.fullmatch(r"[\d\W]+", word)


def main() -> int:
    counts: collections.Counter = collections.Counter()
    for path in SOURCES:
        with open(path, encoding="utf-8") as fh:
            for line in fh:
                if not line.strip():
                    continue
                for raw in json.loads(line).get("keywords", "").split(","):
                    word = normalize(raw)
                    if keep(word):
                        counts[word] += 1

    merged: collections.Counter = collections.Counter()
    for word, count in counts.items():
        singular = word[:-1]
        if word.endswith("s") and singular in counts and counts[singular] >= count:
            merged[singular] += count
        else:
            merged[word] += count

    for concept in sorted(merged):
        print(concept)
    print(f"# {len(merged)} concepts from {SOURCES}", file=sys.stderr)
    return 0


if __name__ == "__main__":
    sys.exit(main())
