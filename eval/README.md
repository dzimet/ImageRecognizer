# Frozen Evaluation Suite (v1)

The measurement layer behind the roadmap's "you can check our numbers" claim.
Everything here is **frozen**: regenerating or editing any v1 file changes the meaning
of historical baselines and requires a version bump (v2) plus a fresh baseline.
CI reads these files; it never runs the generator.

Run locally:

```
PhotoAnalyzerApp eval --album testdata/sample --faces testdata/faces \
    --out metrics.json --baseline eval/baselines.json   # exit 2 on regression
```

## Files
| File | Role |
|------|------|
| `queries-v1.jsonl` | 100 frozen text queries with expected photo ids (generated deterministically by `scripts/gen_eval_queries.py` from freerangestock metadata, hand-reviewed) |
| `tag-aliases-v1.txt` | additive ImageNet-label → keyword vocabulary bridges |
| `face-pairs-v1.txt` | same/different face pair ground truth (`testdata/faces/`, via `scripts/get-testdata.sh`) |
| `baselines.json` | published numbers + regression gate reference (schema `EvalMetrics`) |

## Metric protocols (frozen)
**Text recall@10** — per query: embed with the CLIP text tower, rank the album's
`image_embeddings` by cosine. `recall@10 = |expected ∩ top-10| / min(10, |expected|)`.
Families: `title` (20, single-target paraphrase-free), `keyword` (30, shared by 2..20
photos), `combo` (30, two co-occurring keywords), `rare` (20, single-occurrence
keywords). Ground truth is the dataset's own keyword/title metadata — noisy but frozen
and external to every model we ship. Query encoding defaults to **conceptmax**:
raw query vector plus a concept-vocabulary-expanded variant (`q, c1..c5` from the
nearest vocabulary concepts at cosine ≥ 0.60), max-score fusion (`--query-mode`
keeps `raw` available for A/B). Baseline (raw, mobilenetv2 era): overall 0.596 —
title 1.000 / combo 0.600 / keyword 0.486 / rare 0.350. Current gate: **0.620**
title 1.000 / combo 0.605 / keyword 0.529 / rare 0.400 — the ≥60% roadmap bar is
met on the hard families, not just the titles. Caveat: the concept vocabulary
shares the sample's keyword source, so expansion gains are an upper bound here.

**Tag hit rate + precision** — predicted = active description path (clip-concepts-v1
top-5 when CLIP embeddings exist, MobileNetV2 otherwise), matched against each photo's metadata keywords. A prediction is
*corroborated* when normalized whole-word containment holds either way, or one alias
line holds (prediction contains lhs AND keyword contains rhs). `hit rate` = share of
photos with ≥1 corroborated tag (the successor of the old "34% loose agreement");
`precision` = share of predictions corroborated. Recall against full keyword lists is
deliberately **not** computed: gold carries ~25 context words per photo (seasons,
moods, places) that no top-5 vision tag can cover — micro-F1 over it measured
vocabulary mismatch, not vision quality (it scored 0.021).

**Face pair F1** — one face per portrait photo (largest box area); a pair is predicted
same-person at cosine ≥ `FaceStageCodec.MatchThreshold` (0.45). Micro P/R/F1 over the
`same` class. The frozen set is **20 pairs over 3 people** (Linus Torvalds x5,
Grace Hopper x3, Donald Knuth x2, all Wikimedia public-domain via `get-testdata.sh`);
every pair's cosine was verified through the app pipeline at the 0.45 threshold
before inclusion. `hopper.jpg` (group photo) is used in diff pairs only — its largest
face is not Hopper (0.31 vs her portraits). Crowd/unknown photos only ever enter as
diff pairs for this reason.

## Public anchor corpus (external, comparable)
`eval/coco-anchor-queries.jsonl` — 500 MSCOCO val2017 images (fixed set, seed 42,
recorded in the queries file itself) with one caption-as-query per image; expected
set = anchor images whose first caption matches exactly (all singletons in practice,
so recall@10 = "source photo retrieved within top 10 of 500"). Materialize with
`scripts/get-coco-anchor.sh` (checksum-pinned zips), then:

    PhotoAnalyzerApp analyze testdata/coco-anchor
    PhotoAnalyzerApp eval --album testdata/coco-anchor \
        --queries eval/coco-anchor-queries.jsonl --baseline eval/anchor-baselines.json

**Published anchor** (same pinned models): recall@10 **0.954**. This is deliberately
an easy protocol (exact caption, 500-image corpus) — its job is an external,
other-products-comparable sanity anchor, not the hard bar; the hard families of
queries-v1 remain the optimization target. The weekly CI runs this gate too.

## Query family policy: negation and multi-hop
v1 only scores queries whose expected set can be derived from the ground-truth
metadata. Negation ("photos without people") and multi-hop queries have no such rule
(a photo missing a keyword may still depict it visually), so **v1 excludes them by
rule**; a future v2 would need human-judged negative sets, which this repo is not
yet set up to produce. Exclusion is a protocol decision, not an oversight.

## Regression gate
`--baseline eval/baselines.json` fails (exit 2) when any headline number
(text recall@10 overall, tag hit rate, face pair F1) drops more than 2 percentage
points below baseline. Missing sections (e.g. no `--faces`) never trigger failures.

## Known limitations (honest list)
- Ground truth = stock-photo keywords: noisy, English-centric, category-skewed.
- Negation/multi-hop excluded by protocol rule (see policy above) — no expected-set rule exists.
- Face pair set is small (20 pairs, 3 people) and celebrity-only.
- Anchor corpus is COCO-flavored like the main suite; family-photo ground truth remains the gap.
- Tag protocol rewards vocabulary overlap, not dense captioning quality.
