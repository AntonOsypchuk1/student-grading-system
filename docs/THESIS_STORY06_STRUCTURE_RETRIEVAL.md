# Story 06.1 — Structure-aware evidence routing: offline feasibility study

Baseline: SGS main `8398ca96b29e020a928278689889dbb2be2c3817`. Keep V2 atomic grading and verification unchanged. No remote modifications or model calls are required.

## Reused research

- [DeepRead](https://arxiv.org/abs/2602.05014), [implementation](https://github.com/Zhanli-Li/DeepRead), inspected tree `25360c9f109cdcd29785bbef7e6a36963b50b374` (Apache-2.0): hierarchical section/paragraph coordinates, local neighbor windows, semantic search. Inspected `index/markdown_parser.py`, `tool/read_section.py`, `tool/hybrid_search.py`, `tool/retrieval.py` and `tool/semantic_retrieval.py` (selected portions). Adapt ideas, not copied code or the agent loop/remote reranker.
- [DAPR](https://aclanthology.org/2024.acl-long.236/): document context in passage retrieval. Existing `prepare_embeddings.py` already prefixes `sectionPath`; R0 is not context-free. Do not claim a new contextual-embedding experiment here.

## Protocol

Use frozen `c-diagrams.json`, `annotations.json`, `embeddings-bge-m3.json`. The existing embeddings bind the original criterion descriptions and alternatives and section-prefixed chunks to the prepared hash; no new embedding generation. The prototype is an offline Python script under the existing experiment scripts directory, not another production implementation. No changes to extraction, grading, prompts or C# service contracts.

R0: existing dense cosine ranking, used with the common new budget allocator. R1: same ranking plus a fixed 0.08 additive cosine bonus for explicit task-number matches. R2: R1 plus one adjacent candidate per semantic seed, no recursion. Task-number association assumes the supplied rubric IDs encode the actual assignment task number. This is a pilot convention, not a general inference rule. A missing task number has no bonus. Non-task subheadings cannot reset the active task. OCR/diagram blocks use explicit section paths or an unambiguous native page-task association; cross-task evidence remains globally eligible. Native and OCR blocks are stored in separate streams; neighbors cannot jump streams, cross known task boundaries or jump more than one page. Page/section association is heuristic, not reliable physical reading order.

All arms use the same round-robin allocator and the same 40%, 60%, 80% absolute per-document context budgets, relative to full block catalog with empty criterion route arrays. A selected chunk contributes its complete original source blocks (including unsplit diagrams), each block transmitted once, with per-criterion block ID lists. This whole-block expansion differs from the earlier top-k retrieval experiment and is identical across arms here. No gold passages/grades used for ranking or allocation. Exact UTF-16 source spans and frozen snapshot hashes are validated. Budget includes serialized evidence, pages, task labels, and route IDs, using UTF-8 JSON bytes / 3 as an approximation; it excludes prompt instructions, rubric, response and verification. Not measured LLM tokens or monetary costs. Report routed recall and shared-catalog recall separately; the latter is not a guarantee that a judge will find the correct evidence. Passage relevance annotations are provisional, not independent teacher truth; they do not encode support vs contradiction, so contradictory-evidence recall is not yet measured.

## Run

From repository root (adjust paths to local files):

```powershell
python -m unittest discover -s SGS.Experiments/scripts -p test_compare_structure_retrieval.py
python SGS.Experiments/scripts/compare_structure_retrieval.py SGS.Experiments/experiments/prepared/retrieval-study-01/c-diagrams.json SGS.Experiments/experiments/prepared/retrieval-study-01/annotations.json SGS.Experiments/experiments/prepared/retrieval-study-01/embeddings-bge-m3.json SGS.Experiments/experiments/runs/structure-retrieval-01/report.json
```

Standard library only. Output must be a new file. The report includes hashes, rankings accepted within budget, routes and per-criterion recall. Keep private student data and reports out of public repositories unless authorized.

## Development results

4 documents, 23 criteria, 116 annotated passages. Full serialized catalog estimate: 21,074 tokens across documents. Same absolute caps per document in all arms. All percentages below are micro passage recall.

| Budget | R0 routed/shared | R1 routed/shared | R2 routed/shared |
| --- | --- | --- | --- |
| 40% | 41.38% / 43.97% | 39.66% / 41.38% | 37.93% / 42.24% |
| 60% | 57.76% / 64.66% | 55.17% / 63.79% | 55.17% / 62.07% |
| 80% | 77.59% / 84.48% | 70.69% / 79.31% | 69.83% / 80.17% |

At 60%, R0 routed 67/116, R1 and R2 each 64/116. R2 nevertheless recovered at least one passage for 22/23 criteria versus 21/23 for R0; its macro routed recall was 61.36% versus 58.68%. R2 improved Lab 3 (17/24 vs 15/24) but degraded Lab 4 (21/47 vs 26/47). Even 80% R0 misses 26/116 routed passages and 18/116 shared passages. These are development results for one fixed heuristic and allocator, not evidence against all structural retrieval methods. Do not tune the bonus/neighbor window to maximize these same 116 labels and claim generalization.

## Decision and next step

Do not replace the existing retriever with R1/R2 or enforce strict per-criterion evidence whitelists. Retain R0 as the initial control. Investigate a compact document map and soft candidate hints separately from filtering, preserve globally ranked evidence, and test selective expansion for uncertain/high-credit items. Evaluate contradiction-specific recall with independent annotations, plus graded evidence correctness and actual end-to-end model usage, before enabling restricted context. The target of 25–30k total model tokens across four documents remains a goal, not achieved by this experiment. Port only a validated strategy to `SGS.Application` and route into the service, without duplicating grading logic. Keep final held-out data separate from these development cases. Broader refactoring is out of scope.

Validation: seven local Python unit tests pass (missing/reordered headings, cross-section retrieval, ambiguous OCR, neighbor boundaries, budget/deduplication, provenance, UTF-16 offsets); all 36 document/method/budget rows evaluated. No .NET build necessary for this additive prototype. No LLM inference, network calls or embedding generation by the script.
