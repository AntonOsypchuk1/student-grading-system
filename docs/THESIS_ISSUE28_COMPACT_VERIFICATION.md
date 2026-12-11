# Issue #28 — Compact verification context

## Scope

Keep the initial atomic grading pass, scoring, rubric, selection policy, and deterministic audits unchanged. The optional compact verification mode reduces repeated evidence in the second model request. Full-context verification remains the default and uses the original prompt.

`Experiment__CompactVerificationContext=true` sets `compact_verification_context` in the atomic RPC. The method is reported as `adaptive-verified-compact-v1` even when the policy falls back to full context. The response records the actual verification context mode, reason, and exact fragment IDs supplied to the verifier. The prompt hash distinguishes the full and compact templates.

## Selection policy

Use citations from the relevant criteria in the first pass, preserving each cited fragment's original ID and text, one adjacent fragment on either side, and the nearest preceding PDF page marker. No previous judgment states, explanations or scores are passed to the verifier.

Before making the verification call, use full context if a selected item is critical, has a distinct-evidence group or a deterministic check, has a non-supported effective state, has an audit issue, or lacks citations. Also fall back when compaction produces no usable reduction. This is a whole-verification-pass fallback; there is no extra model call or retry to expand context after a compact response.

Validate all returned evidence IDs against the actually supplied subset, then validate the complete judgment set with the existing scorer. Agreement based on citation-seeded compact context is recorded but does not receive the full-context risk discount. Disagreements and failures retain the existing unresolved-credit semantics. The original full document remains available for deterministic checks and final scoring. Teacher review is still required.

## Offline pilot replay

The four saved V2 atomic responses and the same rubric (raw CRLF SHA-256 `50d10003f61e2896d92682a13d3cd1542224a6143b8595351f68db4b74557d08`) were replayed in Python using historical selection IDs. No additional LLM calls were made. The prepared snapshot SHA-256 is `9757ca7442d2faf87a2ccf21ea0dc362942dff512d6a47dbc339b1af6c1c7f65`.

| Case | Actual mode in replay | Full fragments | Kept fragments | Full catalog bytes | Kept catalog bytes |
|---|---|---:|---:|---:|---:|
| lab01-console | compact | 168 | 46 | 12,664 | 3,998 |
| lab02-static | compact | 145 | 19 | 14,176 | 1,590 |
| lab03-ospf | full | 110 | 110 | 12,585 | 12,585 |
| lab04-firewall | full | 178 | 178 | 17,346 | 17,346 |
| Total | | 601 | 353 | 56,771 | 35,519 |

Serialized evidence-catalog size decreased by 37.43%. These are UTF-8 compact JSON byte counts from Python, not provider-reported tokens, and exclude question, rubric and prompt overhead; .NET JSON escaping can differ. The replay does not establish grading accuracy, actual token savings, latency, or generalization. Compact context is citation-seeded and may omit counterevidence even when the model agrees. The conservative fallback and no-risk-discount policy mitigate but do not eliminate that limitation.

## Local validation and controlled pilot

Apply the patch to the current main revision `8398ca96b29e020a928278689889dbb2be2c3817` or a compatible branch. Run the tests first (mock provider; no paid inference):

```powershell
dotnet test SGS.SemanticAnalysisTests
```

Reuse the same service configuration and experiment settings as the V2 pilot in `THESIS_STORY05_ATOMIC_REFINEMENT.md`. Start the semantic-analysis service with the new code. From the experiment runner's usual working directory, set:

```powershell
$env:Experiment__CompactVerificationContext = 'true'
$env:Experiment__OutputDirectory = 'experiments/runs/atomic-comparison-compact-01'
$env:Experiment__Revision = (git rev-parse HEAD)
$env:Experiment__MaxModelRequests = '12'
dotnet run --project SGS.Experiments -- compare-atomic
```

Use a fresh output directory and record the actual code revision (and any uncommitted changes). All other settings must match the V2 pilot: same frozen prepared dataset, atomic-v2 rubric, pinned model/provider, temperature, output limit and one repetition. The existing runner repeats E0 and E1; its 12-call cap includes all three phases. Use `CompactVerificationContext=false` to run the current full-context control. Do not assume across-run first-pass outputs are identical; inspect initial states and selections before attributing changes to context alone. A future matched-first-pass comparison can isolate the context effect more strictly.

Compare per-case scores and criterion errors, verification failures, disputes, provider-reported input/output tokens, cost and elapsed time. Report verification increment and E1+verification cumulative cost separately. Retain usage for rejected outputs and missing-usage record counts; unknown token counts must not be converted into zero. The compact mode remains experimental and should not be adopted without measuring grading quality.

## Follow-up

If compact verification trades too much correctness for savings, retain full context rather than weakening the evidence requirement. Criterion-level risk and review-policy validation remain separate research work under issue #17.
