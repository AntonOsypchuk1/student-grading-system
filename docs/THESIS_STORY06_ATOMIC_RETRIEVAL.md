# Story 06.2 — Atomic requirement retrieval and local reranking

Base main `8398ca96b29e020a928278689889dbb2be2c3817`. Apply Story 06.1 (`compare_structure_retrieval.py` and its tests) first. The V2 grader, extraction, gRPC, and production retrievers are unchanged. This is an offline development study, not a new grading experiment.

## Research rationale

[BAAI/bge-m3](https://huggingface.co/BAAI/bge-m3) is already used for multilingual dense retrieval. [BAAI/bge-reranker-v2-m3](https://huggingface.co/BAAI/bge-reranker-v2-m3) is a multilingual cross-encoder that scores a query and a candidate passage together. Use its documented Transformers sequence-classification interface, not a new paid API or a second agent. A relevance score does not establish logical entailment, factual correctness or distinct achievement. Do not treat reranker scores as grading scores or calibrated uncertainty. Prior DeepRead/DAPR adaptations and negative R1/R2 results remain in Story 06.1.

## Controlled experiment

- R0: reuse parent criterion's existing dense ranking for each of its atomic items.
- R3: encode `requirement + newline + evidenceRule` for every atomic item using the exact BGE-M3 revision from the frozen embedding file. Reuse the existing section-prefixed chunk vectors; no re-embedding of documents. No criterion weights, scores, reference grades, or human annotations in queries.
- R4: score the first 8 dense candidates per atomic query locally with BGE-reranker-v2-m3; reorder this prefix by raw relevance logits, keep the remaining dense candidates in original order. Fixed prefix size is a development choice; R4 cannot rescue a passage not selected by its candidate generator through reranking alone. Never silently truncate model inputs. Record model revision, local inference durations, pair counts, and snapshot hashes. A dense-only snapshot can be generated and evaluated separately before incurring the reranker CPU cost.

All arms use the same per-item routing schema, complete candidate permutations, whole canonical block delivery, original text/source provenance, single shared block catalog, and round-robin allocator from Story 06.1. No hard section exclusions. Equal absolute per-document budgets are 40/60/80% of the full evidence catalog plus empty atomic routes. This is NOT exactly the earlier criterion-routed R0: atomic mappings add overhead and change allocation fairness. Do not compare numbers across the two protocols as if budgets/serialization were identical. Report routed recall and shared-catalog recall separately. Measure recall at parent criterion by unioning its item routes and also at actual item level using separate labels. UTF-8 JSON bytes / 3 estimates payload size, not measured model tokens; rubric, instructions, output and verification are excluded. No inference on reference grades or annotation data, and no model calls to external services with student text. Model download/metadata uses the Hub; inference is local.

## Annotation and provenance

Use `c-diagrams.json`, `embeddings-bge-m3.json`, `annotations.json`, existing `routeros-atomic-v2.json`, and private `atomic-passage-annotations-draft.json` (distributed separately, not committed). There are 67 atomic requirements; all are listed. Nine items have 23 AI-assisted draft passage mappings derived from the previously selected exact source spans; 58 items remain unreviewed. These labels are not independent, exhaustive or teacher-approved. They were assigned before running the new retrieval comparison, but target known development failures. Review original PDFs before treating any labels as confirmed. A relevant supporting passage may be insufficient to prove the entire requirement. `contradicting` identifies relevant contrary evidence; firewall order requires combining the surrounding context. Do not mistake missing proof for contradiction. `unreviewed` and `no-evidence` are excluded from recall denominators (absence detection is a separate evaluation). Set `reviewed` only after source review, and keep both draft+reviewed and reviewed-only results. Do not paste the whole parent criterion passage set into every item. Do not publish private student material or this annotation file. Freeze labels and the protocol before final held-out testing.

## Run from repository root (PowerShell)

The pre-existing frozen files are expected under `SGS.Experiments/experiments/prepared/retrieval-study-01`. Adjust actual local paths if needed. Copy the downloaded draft atomic annotation file to that directory. Use the existing embedding Python environment; if not installed, `python -m pip install -r SGS.Experiments/scripts/requirements-embeddings.txt`. Prefer the same package versions as the original embedding snapshot; the script records versions for audit. Default CPU, batch size 4; reduce batch size if memory is limited. CUDA only when a compatible local PyTorch/CUDA installation is available.

```powershell
$root = 'SGS.Experiments/experiments/prepared/retrieval-study-01'
$prepared = "$root/c-diagrams.json"
$embeddings = "$root/embeddings-bge-m3.json"
$rubric = 'SGS.Experiments/experiments/datasets/routeros-atomic-v2.json'
$annotations = "$root/annotations.json"
$atomic = "$root/atomic-passage-annotations-draft.json"
$out = 'SGS.Experiments/experiments/runs/atomic-retrieval-01'

python -m unittest discover -s SGS.Experiments/scripts -p 'test_compare_*retrieval.py'
# Step 1: compare R0 vs R3 (only 67 new query embeddings)
python SGS.Experiments/scripts/prepare_atomic_rankings.py $prepared $embeddings $rubric "$out/dense.json" --dense-only
python SGS.Experiments/scripts/compare_atomic_retrieval.py $prepared $embeddings $rubric $annotations $atomic "$out/dense-report.json" --rankings "$out/dense.json"
# Step 2: compare R0 vs R3 vs R4 (at most 536 reranker pairs)
python SGS.Experiments/scripts/prepare_atomic_rankings.py $prepared $embeddings $rubric "$out/reranked.json" --dense-rankings "$out/dense.json"
python SGS.Experiments/scripts/compare_atomic_retrieval.py $prepared $embeddings $rubric $annotations $atomic "$out/report.json" --rankings "$out/reranked.json"
```

No output overwrite. Omit `--rankings` from comparator to measure R0 only. No paid model calls. R3/R4 require local models/weights; model loading and actual inference were not run in the authoring environment because Hugging Face DNS/network access and the libraries were unavailable. Do not substitute mock rankings for real results. The pure ranking/validation/comparison tests use synthetic snapshots, not model quality measurements.

## Measured R0 control

| Budget | Estimated serialized payload tokens | Criterion routed recall | Draft atomic routed recall |
| --- | ---: | ---: | ---: |
| 40% | 8,573 | 39/116 (33.62%) | 9/23 (39.13%) |
| 60% | 12,863 | 60/116 (51.72%) | 12/23 (52.17%) |
| 80% | 17,163 | 77/116 (66.38%) | 18/23 (78.26%) |

The control shows that naively repeating parent query routes for all scoring units is inefficient. R3/R4 must beat this matched control, and also be judged against the earlier criterion-routing study and full-context recall. The primary research criterion is relevant and contrary evidence recall at equal actual prompt budgets, then paired grading correctness and total model consumption. The draft contradiction subset has only one explicitly contrary passage; do not make a robust contradiction-recall claim. If R3/R4 show no consistent improvement, stop tuning this small dataset. If they do improve, test actual grading using frozen V2 and selective verification expansion before production integration. Target approximately half the original native-PDF token count (25–30k total across the pilot) remains aspirational.

Validation: 11 Python tests pass including 4 new tests; exact frozen rubric blob matched current main and actual R0 ran against the four-document dataset. No .NET changes or build required. Model-backed R3/R4, final labels and generalization remain unverified.
