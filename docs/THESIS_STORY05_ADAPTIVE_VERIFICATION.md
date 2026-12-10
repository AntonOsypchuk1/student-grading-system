# Story 05 — Adaptive evidence-verified grading

Status: proposed research specification, 2026-12-10. Baseline: main `bbe197398f594e17f2dc96ba11bd87b65d532b97`.

This document narrows the next implementation stage of [04_ADAPTIVE_METHOD.md](04_ADAPTIVE_METHOD.md) and [05_EXPERIMENT_PLAN.md](05_EXPERIMENT_PLAN.md). It does not replace the broader thesis scope or claim that the proposed method has already been validated.

## 1. Motivation and evidence from SGS

The .NET PDF-input experiment ([protocol](THESIS_PDF_INPUT_COMPARISON_DOTNET.md)) evaluated four original RouterOS reports with the same GPT-4.1 Mini model and page-evidence strategy. The reference grades are AI-assisted provisional assessments, not independent teacher ground truth. One repetition per input mode.

| Metric | SGS extraction | Native PDF |
| --- | ---: | ---: |
| Scored | 4/4 | 4/4 |
| MAE (percentage points) | 6.75 | 9.50 |
| Criterion MAE (normalized pp) | 8.49 | 10.39 |
| Input tokens | 22,595 | 50,250 |
| Output tokens | 3,543 | 2,903 |
| Reported API cost (USD) | 0.0147068 | 0.0247448 |
| Measured work (s, including SGS extraction) | 106.42 | 68.23 |

Both paths produced unsupported conclusions. Examples selected from the actual eight response records:

| Case / criterion | Provisional reference | SGS / native | Failure to investigate |
| --- | ---: | ---: | --- |
| Lab 1 / hypervisor | 10/10 | 10 / 5 | Rubric permits VirtualBox; native score deducts credit. |
| Lab 3 / reset | 2.5/10 | 10 / 10 | Both infer four resets from one documented example. |
| Lab 3 / connectivity | 15/20 | 20 / 20 | Both claim successful external access, although the reference notes no external ping. |
| Lab 4 / firewall rules | 25/35 | 35 / 35 | Both miss the documented unconditional forward accept before later drops. |
| Lab 4 / firewall test | 12.5/15 | 15 / 15 | Both attribute the observed timeout to the rule without resolving rule-order uncertainty. |

The response logs establish that these claims were made; the reference assessments still need independent review against original pages. Valid page numbers and overlapping reference pages are not semantic correctness. Preserve `run.json`, `results.jsonl`, `summary.json`, `prepared.json` and `evidence-review.csv` privately. The frozen and fresh extraction snapshots had identical SHA-256 `9757ca7442d2faf87a2ccf21ea0dc362942dff512d6a47dbc339b1af6c1c7f65`. Do not publish student documents or raw responses without authorization.

**Research question:** Can a locked scoring-unit rubric plus credit-aware selective verification reduce unsupported credit and grading error at a bounded API cost, compared with direct criterion scoring?

## 2. Related work and reuse decisions

| Source | Reuse in SGS | Boundary |
| --- | --- | --- |
| RULERS [1], [code](https://github.com/LabRAI/Rulers) | Lock task-level rubric; use checklist decisions and evidence rules; deterministic conversion to credit | MIT-licensed demo is essay-specific; no port of fixed essay traits or WGR calibration in v1. This is an adaptation, not a reproduction of the full published method. |
| FEVER [2] | Supported / contradicted / insufficient evidence labels | Fact verification labels are adapted to rubric claims; a missing proof is not proof of failure. |
| GradeAgentOps [3], [code](https://github.com/anghelcata/GradeAgentOps) | Strict contracts, bounded repair, provenance | SGS already has contract validation and fragment IDs. Do not import its Neo4j/memory/agent stack. No explicit reusable license was established in the inspected repository; use published method, not copied code. |
| SURE [4], [code](https://github.com/lukekorthals/sure) | Selective re-evaluation and human review | Repository README says estimation/re-evaluation code is not yet released. Adapt the principle, not a purported implementation. Same-model agreement can preserve mistakes. |
| CreditTrace-LLM [5], [code](https://github.com/anghelcata/CreditTrace-LLM) | Directional credit response, locality and paraphrase stability tests | Use controlled variants as a separate diagnostic, not independent real student samples. |
| Geifman and El-Yaniv [6] | Risk–coverage evaluation / abstention | Classification risk guarantees do not automatically transfer to grading. |

No new Python service, vector store, training pipeline, or OCR changes. Implement small C# adaptations using existing SGS interfaces. Record upstream commit and license if any upstream code is copied; preserve required notices. This specification uses algorithmic ideas, not copied source. Novelty claim remains a hypothesis: credit-weighted scheduling and fusion of evidence judgments under a bounded verification budget, with explicit uncertainty and abstention. Do not claim the checklist or selective review themselves are novel.

## 3. Locked atomic rubric (E1)

A scoring unit is an independently assessable requirement with a teacher-approved point value and evidence rule. Compile once per assignment, not per student. A human locks the result before evaluating submissions; store version and canonical SHA-256. No student content or reference grades may modify the rubric. For v1 manually author units from the existing rubric rather than paying for LLM rubric generation.

```text
AtomicRubric { version, assignmentId, criteria[] }
Criterion { id, maxScore, weight, units[] }
ScoringUnit { id, points, requirement, evidenceRule, critical }
UnitJudgment { unitId, state, evidenceIds[], explanation, uncertaintyFlags[] }
state = Supported | Contradicted | InsufficientEvidence
```

Require unique IDs, finite positive points and weights, and sum(unit.points) == criterion.maxScore. Split partial credit into smaller explicit units where legitimate. Do not force holistic writing quality into binary units if the rubric cannot be decomposed without changing meaning; such rubrics are outside this first validation scope. Explicitly represent alternative solutions and dependencies. No additional points for repeated screenshots of the same achievement.

Lab 3 reset: four 2.5-point slots for distinct routers. One reset example can support at most one slot; if its identity cannot be established, represent one generic documented reset and three unresolved slots without inventing a router name. The evidence rule requires distinct router-specific confirmation for additional slots. Lab 4 firewall: separate input logic, address lists, forward state handling and new-traffic/order constraints; split partial-credit anchors only if authorized by the rubric. Do not construct units from desired reference scores.

The first model pass judges all units in one request, returning IDs and concise observations, not arbitrary numeric grades. Use the existing fragment catalog for text, preserving source spans; page-only references are weak observations requiring review. Native PDF remains an optional input mode but is not crossed with every new grading method. Keep full extracted context for the core experiment; do not confound grading improvements with retrieval.

For criterion c with maximum M_c and relative weight W_c, submission scale M, and unit points p_i, define effective credit:

```
w_i = M * (W_c / sum_c W_c) * (p_i / M_c)
```

Thus sum_i w_i = M even when relative weights differ from raw criterion maxima. Let s_i = 1 for Supported, 0 otherwise. The evidence-supported candidate is `G = sum_i w_i*s_i`. Keep `unresolvedCredit = sum_i w_i` over insufficient/contested units separately. `G + unresolvedCredit` is a conditional upper credit estimate (assuming other judgments are correct); it is NOT a statistical confidence bound. Insufficient evidence gets no *confirmed* credit but is never silently converted to a final failing grade. Missing/duplicate/unknown IDs and invalid contracts must abstain or mark affected units unresolved, never fabricate credit. A source pointer proves location, not entailment.

## 4. Adaptive verification (E2)

Reuse exactly the E1 initial judgments; do not perform a second full initial grading. Combine structural evidence checks, optional deterministic checks on explicit trusted inputs, and a separate semantic verifier. The verifier receives the locked requirement and original evidence context, not the first judgment, expected grade or provisional reference. It searches for both supporting and conflicting evidence; it must not simply validate the first explanation. Use the same frozen model initially to isolate the algorithm. Independent prompt/context does not imply independent statistical errors.

### 4.1 Credit-weighted scheduling

Starter heuristic (freeze after development, before final evaluation):

- For each unit, flag `missing/invalid provenance`, `insufficient evidence`, `contradictory observation`, `required distinct evidence missing`, `weak page-only evidence`, `partial extraction relevant to the requirement`, and `critical` (teacher-defined). A generic document-level partial flag may trigger review even if localized relevance is unknown.
- Set u_i = 1 for missing/invalid, contradictory, insufficient or distinct-evidence failures; otherwise 0.5 for weak evidence or relevant extraction uncertainty; otherwise 0.25 for an unverified judgment. These are proposed priorities, not probabilities. Deterministic proof or disproof from an explicit applicable rule can set u_i = 0 for that rule's scope only. A valid ID alone cannot set u_i = 0.
- `priority_i = w_i*u_i`; break ties by critical flag then stable unit ID. Prioritize critical hard conflicts irrespective of weight. Do not trust an LLM's self-reported confidence as the sole signal.
- Select up to K=4 unresolved/unverified units per document, excluding mechanically resolved units. Reserve one slot, if available, for the highest-credit apparently supported unit outside the ordinary top selections (audit confident mistakes). One batched verifier call maximum. If no eligible units, skip it. K and priorities are initial design choices, not measured optima. If more critical conflicts exist than budget, defer remaining conflicts for review.
- Never hide budget exhaustion: record selected units, signals, unresolved units, and whether verifier was skipped/failed. No automatic repeated calls.

### 4.2 Fusion and review

For each selected unit, compare initial and verifier judgments with provenance and applicable deterministic checks. If both valid semantic judgments agree and neither is contradicted by a reliable deterministic rule, retain the state. If they disagree, evidence is invalid, or a relevant hard conflict persists, mark unresolved and retain both judgments. A deterministic proof/disproof may resolve a unit only if its explicit preconditions cover the whole unit; otherwise flag uncertainty. Unselected units keep initial judgments and an unverified marker. Do not average scores to conceal conflicts. Verification can remove unjustified credit but can also incorrectly withhold valid credit; measure both.

Define residual `R = sum_i(w_i*u_i)/M`. Use the same scale above, reducing agreed verified units to 0.25 only if neither weak evidence nor conflict flags remain; disagreement or unresolved evidence stays at 1. This is an interpretable uncalibrated credit-weighted uncertainty indicator, not P(error). Unverified strong units remain at 0.25; no claim of automatic safety from a single judgment. Retain unresolved-credit amount and hard flags independently. For v1 all grades are provisional and require review, with candidate scores and priorities for analysis. Only study hypothetical acceptance thresholds offline using independent labels; do not authorize automatic grading until validated. Future calibration estimates P(|G - teacherGrade| >= delta), e.g. delta=10 normalized pp, on separate validation data. Risk-coverage must include failed attempts as abstentions; report dangerous errors and accepted-case MAE at each coverage. No Brier/AUROC probability claim without adequate labeled data.

## 5. Focused experimental protocol

| Configuration | Initial evaluation | Verification | Purpose |
| --- | --- | --- | --- |
| E0 | Existing `llm-page-evidence-v1` | None | Direct criterion-score baseline |
| E1 | Locked atomic rubric | None | Effect of decomposition and deterministic aggregation |
| E2 | Reuse the exact E1 response | Bounded credit-aware verification | Incremental effect of the proposed method |

Three configurations, at most three requests per document in a complete run (E0 + E1 + at most one E2 verification). The E2 cumulative cost includes E1; report additional verifier cost separately. Existing E0 pilot can be reused for development only; for final held-out comparison rerun E0 under the same model/provider/document/rubric settings, controlling original requirements, extraction snapshot and output budget. Atomic output may need a different predeclared cap if truncation prevents completion; report actual usage and do not hide failures. No extra repetitions/model matrix until the method works. First run free or offline fixtures; paid run only after explicit budget approval. No live calls in this specification.

**Important limitation:** E1 vs E2 demonstrates whether verification helps, not whether risk-based prioritization beats a fixed verification budget. For a claim specifically about scheduling, add a small matched-budget diagnostic in E2: compare selecting K units by credit-risk vs stable fixed order, with identical verifier and context. Cache per-unit verifier outputs for an offline selection replay if the prompt is fixed per unit and independent of the selection; otherwise run one extra fixed-policy batch on the same held-out subset and report it separately. Do not present replay cost as measured live latency or projected token savings as measured cost. If this diagnostic is unaffordable, narrow the claim to the complete method versus E1; do not assert scheduler superiority.

### Data and labels

- Development: four existing RouterOS PDFs and the observed failure cases; no generalization claims. Review original pages and lock rubric units before comparing. Synthetic/edited cases below are regression fixtures only.
- Held-out: independent real submissions, preferably laboratory reports and short theoretical answers if available and independently graded; group split by assignment/student/document family so paraphrases cannot leak. Freeze rubric, policies, thresholds, references, and model settings before testing. Start with all feasible labeled cases; report actual N and uncertainty rather than pretending a small sample is representative. The earlier 200–300 submission target is aspirational, not a prerequisite for a pilot. No programming/general-domain claims without appropriate evidence.
- Annotate unit state, evidence location, and credit independently of model responses. Resolve disagreements with reviewer adjudication; record disagreements and source provenance. Provisional references are not ground truth. Use adjudicated total and unit labels to quantify error. Report unavailable labels, and do not count unlabeled units as correct.

### Minimum metrics (one shared report)

- Paired grade MAE and normalized criterion MAE, bias, scored/failed coverage; report all-attempt coverage and common successful subset. Unit state confusion and macro-F1 on labeled units.
- Unsupported awarded credit = sum of awarded effective points where reference is contradicted/insufficient. Wrongly withheld supported credit = sum of reference-supported effective points not awarded. Separate disputed/missing human labels and unverifiable pointers from these outcomes.
- Review/abstention rate, risk–coverage curve and accepted-case dangerous-error rate at predeclared thresholds; no automatic acceptance from the pilot.
- Model calls, actual input/output tokens and reported cost, RPC and preparation time; missing usage records remain missing. Record model ID, provider, rubric hash, source hash, prompt versions, revision, and E1-to-E2 lineage.

### Regression fixtures (no paid requests required for deterministic policy tests)

| Fixture | Expected behavior |
| --- | --- |
| One reset screenshot for four routers | At most 2.5 confirmed points; three unresolved slots |
| Duplicate same reset evidence | No additional credit; cannot satisfy distinctness |
| Local ping only | No confirmed external-connectivity credit |
| Unconditional forward accept before drop | Flag contradiction if verified rule order; otherwise unresolved, never infer effective blocking |
| Rule test timeout without final rule order | Do not infer causality; unresolved order requirement |
| VirtualBox explicitly allowed | No penalty solely for not using VMware |
| Add/remove independent valid proof | Credit changes only for affected unit/dependencies |
| Meaning-preserving paraphrase | No material credit change |
| Verifier disagrees / fails / budget exhausted | Retain both results, unresolved flag, review |
| Nonuniform criterion weights, duplicate unit IDs, missing scores | Correct normalization or rejection; no silent fallback |

Deterministic fixture tests simulate judgments to test code, not model quality. The semantic behavior of controlled variants is assessed separately when real model calls are authorized. Record target unit and dependent units; a legitimately coupled requirement is not a locality error.

## 6. Implementation plan and acceptance criteria

One story: **Adaptive Evidence-Verified Grading**. Additive strategy versions `llm-atomic-v1` and `adaptive-verified-v1` (names proposed). Reuse `SGS.Grading`, `SemanticAnalysis.Service`, `EvaluateDocument`, `OpenAnswerEvaluationPipeline`, source mapping and `SGS.Experiments`; extend contracts additively. Keep legacy paths and PDF comparison operational. Prefer one new provider/orchestrator and pure scoring/scheduling policy rather than many abstractions. Model-specific transport stays behind current service boundary. No changes to front end for this story.

1. Implement locked rubric schema, validation, and pure credit aggregation in `SGS.Grading`; author and review RouterOS atomic rubrics. Unit tests first, no network.
2. Add atomic evidence provider with shared fragment catalog and compact structured prompt. Store initial judgments and their evidence. Implement independent verifier prompt, bounded selection, conflict fusion and trace. Reuse existing retries only if explicitly budgeted; default no paid retries in comparison.
3. Wire additive gRPC models and runner configuration; reuse E1 snapshot for E2, preserve diagnostics, measure actual calls/tokens/cost. Add deterministic mocked transport tests and real-input preflight. No live model required for these tests.
4. Review pilot labels, run one development comparison when approved, then freeze policies and run held-out evaluation. Evaluate the scheduling diagnostic only if needed to substantiate the specific adaptive claim.

Done when old tests and new contract/aggregation/scheduling tests pass, three configurations run through the existing .NET service, all missing evidence and conflicts are auditable, call bounds are enforced, and a reproducible report records results and limitations. Scientific success is measured, not assumed: E1 should improve unsupported credit versus E0 without unacceptable withheld credit; E2 should improve reliability versus E1 at a bounded incremental cost. If not, report the negative result and retain the simplest effective method.

## 7. References

[1] *From Rubrics to Reliable Scores: Evidence-Grounded Text Evaluation with LLM Judges (RULERS)*, EMNLP 2026. [ACL Anthology](https://aclanthology.org/2026.emnlp-main.566/); [arXiv:2601.08654](https://arxiv.org/abs/2601.08654). Earlier preprint title: *RULERS: Locked Rubrics and Evidence-Anchored Scoring for Robust LLM Evaluation*.

[2] Thorne, J., Vlachos, A., Christodoulopoulos, C., Mittal, A. (2018). *FEVER: a Large-scale Dataset for Fact Extraction and VERification*. NAACL. [ACL Anthology](https://aclanthology.org/N18-1074/).

[3] *GradeAgentOps: A Verification-First Framework for Evidence-Anchored LLM Exam Grading*. AI, 7(6), 198 (2026). [DOI](https://doi.org/10.3390/ai7060198).

[4] Korthals, L., Akrong, E., Geller, G., Rosenbusch, H., Grasman, R., Visser, I. (2026). *Towards Reliable LLM Grading Through Self-Consistency and Selective Human Review: Higher Accuracy, Less Work*. Machine Learning and Knowledge Extraction, 8(3), 74. [DOI](https://doi.org/10.3390/make8030074).

[5] *CreditTrace-LLM: Auditing Rubric-Point Responsiveness and Credit Locality in LLM-Based Automated Grading*. Computers, 15(9), 571 (2026). [DOI](https://doi.org/10.3390/computers15090571).

[6] Geifman, Y., El-Yaniv, R. (2017). *Selective Classification for Deep Neural Networks*. NeurIPS 30. [Proceedings](https://papers.neurips.cc/paper/2017/hash/4a8423d5e91fda00bb7e46540e2b0cf1-Abstract.html).

Accessed 2026-12-10. Source review used indexed publication records/abstracts and inspected RULERS, GradeAgentOps and SURE repository contents. Some publisher full-text pages were inaccessible; do not assert exact published formulas or reproduce results without checking the full papers. Before thesis submission complete bibliographic metadata from publisher records. This is a focused related-work review, not a systematic review or proof of novelty.
