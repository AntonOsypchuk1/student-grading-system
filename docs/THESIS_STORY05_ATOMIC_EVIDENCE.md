# Story 05.2 — Draft RouterOS rubrics and atomic evidence classification

Baseline: main `cf383a2a155f911e3db2001f74d746fa4b8baf91`, after Story 05.1. This implements the next component in `SemanticAnalysis.Service/Evaluation`, not in `SGS.Grading` or an experiment-only grading implementation.

## Rubric review

`SGS.Experiments/experiments/datasets/routeros-atomic-v1.json` contains four author-review **drafts** derived from the existing `routeros-pilot-v1.json` assignment rubrics, preserving all original criterion IDs, maximum scores and relative weights. It does not contain reference grades, answer keys, student responses or evidence labels. Each item preserves a point block stated by the source rubric; where the source allows credit per router, use separate equal-credit slots. Do not optimize the rubric to reproduce the existing provisional total grades.

| Assignment | Criteria | Scoring units |
| --- | ---: | ---: |
| Lab 1 — Console | 7 | 19 |
| Lab 2 — Static routing | 5 | 14 |
| Lab 3 — OSPF | 5 | 16 |
| Lab 4 — Firewall | 6 | 18 |
| Total | 23 | 67 |

Author decisions requiring approval before freezing: distinct reset slots permit one anonymous documented reset for the first slot; additional slots need distinct router-specific proof. External connectivity and firewall rule-order/causality items have critical flags. These are proposed escalation signals, not extra deductions. Other compound point blocks are left intact to avoid inventing a finer allocation. Consequently binary judgments cannot reproduce every discretionary partial-credit amount in the previous reference, e.g. 7.5/10 for three links or 2.5/5 for incomplete causal proof. Split such blocks only with rubric-author approval before the held-out comparison. Keep the original baseline labels unchanged; independent atomic labels and any revised reference scales must be recorded separately. A rubric fingerprint is a content identifier, not approval. This patch does not lock an approved version or generate ground-truth judgments.

## Component contract

- `AtomicEvidenceProvider` uses the existing `IStructuredPromptRunner`, new `EvaluateAtomicRubric.prompt.yaml`, and the existing `EvidenceFragmentCatalog` (temporarily reused from `SGS.Grading`, no new logic in that project). Full extracted text, not retrieval-selected context, is used in this step. No PDF transport, OCR or extraction changes.
- Input is the question, rubric requirements/evidence rules and original text fragments. The prompt receives neither item points nor previous grades/references. The model returns one raw state, explanation and exact fragment IDs per unit; it cannot supply numeric scores. JSON unmapped fields are rejected. Only the canonical state strings are accepted. `AtomicEvidenceBatch` preserves the exact fragment texts, UTF-16 offsets, judgments and rubric fingerprint.
- `AtomicRubricScorer.Score(rubric, batch)` checks the fingerprint and validates the complete judgment set and references using the existing scorer. Invalid data throws, not a zero grade. Distinct group reuse remains conservatively unresolved. Valid IDs do not establish entailment or prove that different fragments represent distinct events.
- `SemanticKernelPromptRunner` allows the new prompt and invokes it at most once at the application level, including on malformed JSON, missing required fields and output-limit failure. Existing prompts retain previous retry behavior. SDK/provider-level transport retries and cost telemetry are separate concerns to address in experiment integration; this does not claim an absolute billable-call cap. No additional repair invocation in this step.
- DI registers provider and scorer as separate concrete services. No change to the existing gRPC request/response, `IEvaluationPipeline`, strategy registry, `SGS.Experiments` runner or legacy production flows. The next adaptive pipeline must call the provider then scorer, preserve E1 judgments and return abstention on malformed batches. E2 must reuse E1, not grade it again. Record source/context hash, approved rubric hash, model/provider/usage, and fragment provenance in the integration step. Do not run the old command expecting E1 results yet.

## Validation

```powershell
dotnet test SGS.SemanticAnalysisTests --filter 'FullyQualifiedName~Atomic|FullyQualifiedName~PromptRunnerTests'
```

Tests exercise the actual rubric data, deterministic scoring, provider contract, and actual SK YAML/connector with a fake HTTP handler. They do not test semantic model quality. Offline structural checks compare the draft rubrics to the frozen dataset: criterion IDs, maxima, weights, unique items and exact point totals. No paid or free model call is required for this patch. The existing model response usage logs are unchanged; per-attempt experiment telemetry remains part of integration. No additional E0/E1/E2 experiment is performed in this step.
