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
and external to every model we ship. Baseline (mobilenetv2 era): overall 0.596 —
title 1.000 / combo 0.600 / keyword 0.486 / rare 0.350; the ≥60% roadmap bar must be
met on these hard families, not the titles.

**Tag hit rate + precision** — predicted = MobileNetV2 top-5 with the default 0.10
score floor, matched against each photo's metadata keywords. A prediction is
*corroborated* when normalized whole-word containment holds either way, or one alias
line holds (prediction contains lhs AND keyword contains rhs). `hit rate` = share of
photos with ≥1 corroborated tag (the successor of the old "34% loose agreement");
`precision` = share of predictions corroborated. Recall against full keyword lists is
deliberately **not** computed: gold carries ~25 context words per photo (seasons,
moods, places) that no top-5 vision tag can cover — micro-F1 over it measured
vocabulary mismatch, not vision quality (it scored 0.021).

**Face pair F1** — one face per portrait photo (largest box area); a pair is predicted
same-person at cosine ≥ `FaceStageCodec.MatchThreshold` (0.45). Micro P/R/F1 over the
`same` class. v1 has only 6 pairs — treat the number as a smoke test, not a
measurement; growing the pair set is a roadmap task.

## Regression gate
`--baseline eval/baselines.json` fails (exit 2) when any headline number
(text recall@10 overall, tag hit rate, face pair F1) drops more than 2 percentage
points below baseline. Missing sections (e.g. no `--faces`) never trigger failures.

## Known limitations (honest list)
- Ground truth = stock-photo keywords: noisy, English-centric, category-skewed.
- No negation/multi-hop query families in v1 (needs a different expected-set rule).
- Face pair set is tiny (6 pairs, 2 people).
- No public anchor corpus yet (MSCOCO-val subset planned alongside P1-4 follow-ups).
- Tag protocol rewards vocabulary overlap, not dense captioning quality.
