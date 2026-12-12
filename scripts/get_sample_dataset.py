#!/usr/bin/env python3
"""Downloads a sample photo dataset from freerangestock.com into testdata/sample/
(gitignored) for scale-testing analyze / incremental scanning / captioning.

The site's v2 backend (POST /api/v1/image/categories) lists photo records carrying
a clean ~1000px JPEG URL on legacy.freerangestock.com/sample/. Content is
royalty-free with no attribution required; a polite delay sits between requests.

Outputs:
  testdata/sample/frs_<id>.jpg        images
  testdata/sample/metadata.jsonl      {id, file, category, title, keywords, description}

Usage: scripts/get_sample_dataset.py [target_count]   (default 400)
"""

import json
import os
import subprocess
import sys
import time
import urllib.request

TARGET = int(sys.argv[1]) if len(sys.argv) > 1 else 400
OUT = os.path.join(os.path.dirname(__file__), "..", "testdata", "sample")
META = os.path.join(OUT, "metadata.jsonl")
UA = "Mozilla/5.0 (X11; Linux x86_64) PhotoAnalyzer-testdata/1.0 (https://github.com/dzimet/ImageRecognizer; dev@test.local)"

CATEGORIES = [
    "animals-insects", "arts-culture", "business", "computers", "education",
    "food-and-drinks", "health-and-fitness", "industry-agriculture", "interiors",
    "landmarks", "landscapes-nature", "letters-and-numbers", "military", "objects",
    "other", "people", "signs-symbols", "sky-and-clouds", "space",
    "sports-recreation", "technology", "transportation", "travel-vacation",
    "vintage-photos", "wallpapers",
]


def http_get(url: str, binary: bool = False, timeout: int = 60):
    req = urllib.request.Request(url, headers={"User-Agent": UA, "Accept": "*/*"})
    with urllib.request.urlopen(req, timeout=timeout) as resp:
        data = resp.read()
    return data if binary else data.decode("utf-8", errors="replace")


def list_records():
    for cat in CATEGORIES:
        for page in range(1, 7):
            url = ("https://v2-backend.freerangestock.com/api/v1/image/categories"
                   f"?page={page}&items=50&filter=popular-30&type=all&licenseType=free-range&categories={cat}")
            try:
                body = http_get_post(url)
                data = json.loads(body).get("data") or []
            except Exception:
                break
            for item in data:
                images = item.get("images") or []
                if not images or "image" not in images[0]:
                    continue
                yield {
                    "id": item["id"],
                    "category": (item.get("gallery") or {}).get("title", ""),
                    "title": item.get("title", ""),
                    "keywords": item.get("keywords", ""),
                    "description": item.get("description", ""),
                    "image": images[0]["image"],
                }
            time.sleep(0.3)


def http_get_post(url: str) -> str:
    req = urllib.request.Request(url, method="POST", data=b"",
                                 headers={"User-Agent": UA, "Accept": "*/*"})
    with urllib.request.urlopen(req, timeout=30) as resp:
        return resp.read().decode("utf-8", errors="replace")


def is_jpeg_head(data: bytes) -> bool:
    return data[:3] == b"\xff\xd8\xff"


def main():
    os.makedirs(OUT, exist_ok=True)
    have = {f for f in os.listdir(OUT) if f.startswith("frs_")}
    count = len(have)
    with open(META, "a") as meta:
        for rec in list_records():
            if count >= TARGET:
                break
            dest = os.path.join(OUT, f"frs_{rec['id']}.jpg")
            if f"frs_{rec['id']}.jpg" in have:
                continue
            try:
                data = http_get(rec["image"], binary=True, timeout=90)
            except Exception:
                continue
            if not is_jpeg_head(data) or len(data) < 5000:
                continue
            with open(dest, "wb") as f:
                f.write(data)
            meta.write(json.dumps({
                "id": rec["id"], "file": os.path.basename(dest),
                "category": rec["category"], "title": rec["title"],
                "keywords": rec["keywords"], "description": rec["description"],
            }) + "\n")
            meta.flush()
            count += 1
            if count % 50 == 0:
                print(f"fetched {count}", flush=True)
            time.sleep(0.35)
    print(f"done: {count} file(s) in {OUT}/")


if __name__ == "__main__":
    main()
