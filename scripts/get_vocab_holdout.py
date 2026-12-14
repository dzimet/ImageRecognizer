#!/usr/bin/env python3
"""Fetch a metadata-only holdout slice from freerangestock for P2-8
(vocabulary independence). Lists photo records exactly like
get_sample_dataset.py but downloads NO images and EXCLUDES every photo id
present in testdata/sample/metadata.jsonl (the gold 400). Output keywords
are therefore disjoint — per photo — from the eval gold keyword set.

Output: testdata/vocab-holdout/metadata.jsonl

Usage: scripts/get_vocab_holdout.py [target_count]   (default 3000)
"""

import json
import os
import sys
import time

sys.path.insert(0, os.path.dirname(__file__))
from get_sample_dataset import CATEGORIES, http_get_post  # noqa: E402

TARGET = int(sys.argv[1]) if len(sys.argv) > 1 else 3000
ROOT = os.path.join(os.path.dirname(__file__), "..")
OUT_DIR = os.path.join(ROOT, "testdata", "vocab-holdout")
OUT = os.path.join(OUT_DIR, "metadata.jsonl")
GOLD = os.path.join(ROOT, "testdata", "sample", "metadata.jsonl")


def gold_ids():
    ids = set()
    with open(GOLD, encoding="utf-8") as fh:
        for line in fh:
            if line.strip():
                ids.add(json.loads(line)["id"])
    return ids


def main() -> int:
    if not os.path.exists(GOLD):
        print(f"gold metadata missing: {GOLD}", file=sys.stderr)
        return 1
    skip = gold_ids()
    os.makedirs(OUT_DIR, exist_ok=True)

    have = set()
    if os.path.exists(OUT):
        with open(OUT, encoding="utf-8") as fh:
            for line in fh:
                if line.strip():
                    have.add(json.loads(line)["id"])

    count = len(have)
    seen_this_run = set()
    with open(OUT, "a", encoding="utf-8") as meta:
        for cat in CATEGORIES:
            for page in range(1, 7):
                url = ("https://v2-backend.freerangestock.com/api/v1/image/categories"
                       f"?page={page}&items=50&filter=popular-30&type=all&licenseType=free-range&categories={cat}")
                try:
                    data = json.loads(http_get_post(url)).get("data") or []
                except Exception:
                    break
                for item in data:
                    if count >= TARGET:
                        break
                    rid = item.get("id")
                    if rid in skip or rid in have or rid in seen_this_run:
                        continue
                    seen_this_run.add(rid)
                    meta.write(json.dumps({
                        "id": rid,
                        "category": (item.get("gallery") or {}).get("title", ""),
                        "title": item.get("title", ""),
                        "keywords": item.get("keywords", ""),
                        "description": item.get("description", ""),
                    }) + "\n")
                    count += 1
                    if count % 250 == 0:
                        print(f"fetched {count}", flush=True)
                time.sleep(0.3)
            if count >= TARGET:
                break
    print(f"done: {count} record(s) in {OUT}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
