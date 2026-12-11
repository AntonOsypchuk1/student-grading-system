# Story 05.5 — Evidence verification refinement (v2)

Development patch based on PR #32 head `17033f4c8be976fd66c94be1cdb5e2bca17d0ee3` plus the locally applied Story 05.4 integration patch (`sgs-atomic-comparison-v1.patch`). Preserve the v1 experiment artifacts and prompt hashes; v2 changes the atomic strategy identifiers (`llm-atomic-v2`, `adaptive-verified-v2`) and rubric fingerprint schema. Do not mix v1/v2 attempts under one method version. No change to E0 or document extraction.

## Why refine v1?

The paired pilot evaluated four actual RouterOS reports and all 67 atomic items. E0/E1/E2 candidate grades: 100/100/100, 100/90/90, 94/85/85, 100/100/100. Against provisional reference grades (100, 100, 82.5, 84.5), MAE was 6.75/7/7 pp. The verifier agreed with all 16 selected labels, even on incorrectly interpreted evidence. Its incremental 4 requests consumed 28,788 input tokens and 1,577 output tokens ($0.0140384). Full run: 12 requests, $0.0468688. These are observed v1 results, not evidence of v2 performance.

| Failure | Targeted v2 change |
| --- | --- |
| Lab 2, reset slots: overlapping references despite two different reported reset methods | Allow independently anchored, exact non-overlapping proof spans, with shared contextual citations. |
| Lab 3, reset slots: same three references used four times; conflict never selected as a full group | Schedule the complete conflict group, and permit replacement of agreed raw Supported judgments with the verifier's independently checked evidence allocation. |
| Lab 4, rule order: both LLM passes accept an unconditional forward rule before a later drop | Opt-in deterministic conflict check before semantic selection; withhold credit and preserve the initial judgment and offending fragment IDs. |
| Lab 3, addressing: verifier calls identical /24 prefixes distinct; external reachability and causal tests also require careful interpretation | Prompt explicitly checks predicates, subnet overlap, destinations, order, and observed behavior; not yet an implemented subnet parser. |
| Risk stays identical because global partial extraction masks agreement | Keep semantic and extraction uncertainty separate; report both components on each item. |

## Implementation

- `AtomicEvidence.DistinctProof` optionally contains `EvidenceId` and a verbatim unique substring `Text` of one cited fragment. Existing judgments without the optional field retain conservative shared-ID checking. When both grouped Supported items have valid proofs, compare exact proof text and overlap; identical proofs or overlapping spans remain unresolved. Reject nonexistent, ambiguous or fabricated spans. Non-overlapping text is **not** a semantic proof of different events; both prompts require distinct observed achievements. This is a structural check, not automatic grading authorization.
- Whole-group selection: rank conflicting groups by total credit-weighted priority and allocate a complete group when it fits the four-unit budget, before individual critical conflicts and the supported audit. This may consume all four slots; report the rest as unselected. A partial recheck cannot release another item's withheld credit. For a completely rechecked group, use the verifier's valid proof allocation on agreed raw states and rescore the group; disagreement remains unresolved. Initial InsufficientEvidence is never upgraded to Supported merely because a verifier claims support.
- `routeros-forward-shadowing-v1` is an explicitly configured, narrow deterministic conflict signal, not a general RouterOS parser. It matches exact unqualified `add chain=forward action=accept` and subsequent `add chain=forward action=drop` commands (optional quoted comments), within 1,200 characters of source order. Conditional accepts, disabled or explicitly positioned accepts, reverse order and other chains do not match this narrow syntax. It cannot establish that commands were actually applied, final active order, or absence of unparsed predicates; examples or omitted edits can create a false alarm. Consequently it marks affected units unresolved, never claims actual failure or awards credit for absence of a match. It is enabled only for the two explicitly applicable rubric items in `routeros-atomic-v2.json`: new-forward-traffic rule order and causal/control test consistency. E1 is not gated by this check; E2 is. The LLM cannot reverse this hard conflict, so the policy excludes these already flagged units from its paid verification selection. All items still require review.
- Revised prompts ask for counterevidence, complete requirement checks, distinction of task examples from student execution, distinct occurrence allocation, actual predicates rather than comments, and minimal evidence references. Verifier receives only selected criteria and the related distinct groups, not unrelated rubric criteria, prior judgments or grades. All original evidence fragments remain available to avoid hiding counterevidence; measure actual token savings rather than assume them.
- Semantic uncertainty `s`: 1 for unresolved/conflicting or unverified contradiction; 0.25 for other unverified judgments; 0.125 for agreed judgments without hard issues. Extraction uncertainty `e`: 0.25 for partial extraction, 0 for complete. Combined priority indicator `u = s + (1-s)*e`; priority `w*u`; overall indicator `sum(w*u)/M`. Values are initial heuristics, not probabilities. Same-model agreement is weak evidence and can remain wrong; reducing the indicator does not establish lower actual error. Every candidate remains provisional. The extraction component never decreases merely because the model agrees.
- The additive gRPC fields preserve proof spans and separate uncertainty components. The new runner requires nonempty revision provenance; commit the intended changes locally before recording `git rev-parse HEAD`, or separately record the dirty diff. Existing v1 run had an empty revision. No other architecture refactoring is included.

## Offline diagnostic (not a model experiment)

The four saved v1 response traces were inspected. A Python mirror of the exact narrow command regex and distance test found no matches in Labs 1–3; in Lab 4 it found E0064 at UTF-16-compatible source offset 2569 (`add chain=forward action=accept comment="Allow forwarding"`) and E0068 at 2778 (`add chain=forward action=drop comment="Drop everything else"`). With the two opted-in items (10 and 5 effective points), applying only this gate to unchanged E1 judgments would change Lab 4's candidate from 100 to 85, leaving 15 unresolved, not proven failed. This is a diagnostic calculation using recorded output, not an executed C# test or newly measured grade. Lab 2 has distinct exact anchor strings in E0016 and E0019; old output did not contain anchors and cannot be silently treated as if it did. Lab 3's identical old citations remain unresolved; future verifier must actually supply defensible distinct evidence. No claim about prompt improvements until a new model call is made. V2 rubric totals and original criterion/point parity checked offline (23 criteria, 67 items). Raw student responses remain private.

## Local validation and next controlled pilot

```powershell
dotnet test SGS.SemanticAnalysisTests --filter 'FullyQualifiedName~Atomic|FullyQualifiedName~PromptRunnerTests|FullyQualifiedName~GrpcEvaluationTests'
```

The new regression fixtures cover same-context distinct spans, overlapping/duplicate/fabricated proofs, group repair, partial-group safety, the narrow command-pattern negative controls, deterministic-only E2, separate uncertainty components, reduced verifier rubric context and gRPC serialization. They use fixture judgments, not measured semantic accuracy. Compile and execute locally before spending API tokens.

After approving the draft rubric and passing tests, use the same service model/provider/JSON mode/4096 limit and the same prepared snapshot as the prior pilot. Change only the atomic rubric path/output directory, supply the revision and keep the 12-call maximum:

```powershell
$env:Experiment__AtomicRubricPath = 'experiments/datasets/routeros-atomic-v2.json'
$env:Experiment__OutputDirectory = 'experiments/runs/atomic-comparison-02'
$env:Experiment__Revision = (git rev-parse HEAD)
$env:Experiment__MaxModelRequests = '12'
$env:Experiment__Repetitions = '1'
dotnet run --project SGS.Experiments -- compare-atomic
```

Use the existing dataset/prepared/service/API-key settings. Run once, inspect all item judgments, actual costs, new group selections, hard conflict flags, and withheld supported credit. The initial and verifier prompts may still return invalid or incomplete outputs; no retry expansion. Same development cases are not held-out data, and their provisional references are not independent teacher labels. A successful repair on these cases would justify testing a frozen v2 on independent submissions, not a claim of general superiority. No extra paid model comparisons or broad refactoring until then.
