# Story 05.4 — Paired atomic and adaptive grading experiment

Base: PR #32 (`8210a5111058dfa26e7da5331dd424398bb40586`) **plus Story 05.3** (`sgs-adaptive-verification-v1.patch`). Apply 05.3 first if not already present. This adds a separate authenticated `EvaluateAtomicDocument` RPC, not new conditions in the legacy criterion pipeline. `AdaptiveEvaluationPipeline` calls the existing provider/scorer/risk estimator once, then optionally verifies that batch. The paired result includes both candidates, original and effective judgments, verifier judgments, selected/unselected IDs, fragments with exact offsets and the rubric/context fingerprints. There is no duplicated grader in the runner. All results remain provisional and require review. Failed initial grades abstain; verifier failures retain the initial result and conservative E2 behavior, or abstain if E2 cannot produce a valid result.

## Controlled model transport

The scoped `AtomicModelCalls` collector and `AtomicOpenRouterHandler` wrap the existing Semantic Kernel factory/connector for the controlled RPC only. The wrapper validates the configured OpenRouter model/endpoint, forces temperature 0, JSON mode, max output tokens, requested provider with no fallback, and usage reporting. It records actual model/provider, completion status, generation IDs, raw model content, tokens, cost, latency, and YAML SHA-256; rejects wrong routing/refusals/truncation; blocks additional HTTP sends through the wrapper. Ordinary SK prompts and page-evidence baseline are unchanged. This is a bound on observed application/HTTP-handler sends, not a provider billing guarantee if a connection fails after submission. Missing telemetry is explicitly reported and not imputed as zero. The selected verifier receives the original full text and locked rubric, not E1 judgments. No automatic retries. E2 reuses E1.

## Run the development pilot

Use the previously frozen `c-diagrams.json` and matching original manifest; the command validates byte hash, dataset/rubric identity, source spans and page labels before any grading. Both E0 and E1/E2 receive the identical page-tagged extracted text, with no retrieval or fresh OCR. The initial four atomic rubrics are drafts; review/approve their requirements and independently label before a final held-out study. This run is a diagnostic, not a validation of scientific novelty or calibrated risk. Raw artifacts contain student data; do not publish them.

From repository root, start the service in a separate PowerShell terminal with existing OpenRouter and gRPC keys configured:

```powershell
$env:SemanticKernelSettings__Provider = 'OpenRouter'
$env:SemanticKernelSettings__OpenRouter__Model = 'openai/gpt-4.1-mini'
$env:SemanticKernelSettings__OpenRouter__Endpoint = 'https://openrouter.ai/api/v1'
$env:SemanticKernelSettings__OpenRouter__MaxTokens = '4096'
$env:SemanticKernelSettings__OpenRouter__RequireJsonObject = 'true'
dotnet run --project SemanticAnalysis.Service --launch-profile http
```

Runner terminal:

```powershell
$env:Experiment__DatasetPath = 'experiments/datasets/routeros-pilot-v1.json'
$env:Experiment__PreparedPath = 'experiments/prepared/retrieval-study-01/c-diagrams.json'
$env:Experiment__AtomicRubricPath = 'experiments/datasets/routeros-atomic-v1.json'
$env:Experiment__OutputDirectory = 'experiments/runs/atomic-comparison-01'
$env:Experiment__ServiceUrl = 'http://localhost:5042'
$env:Experiment__ModelLabel = 'openai/gpt-4.1-mini'
$env:Experiment__Repetitions = '1'
$env:Experiment__TimeoutSeconds = '600'
$env:Experiment__Revision = (git rev-parse HEAD)
$env:Experiment__MaxModelRequests = '12'
dotnet run --project SGS.Experiments -- compare-atomic
```

The explicit request budget must cover `3 * number of documents`; for the four-case pilot at most 12 observed model HTTP sends. The command does not execute until explicitly run. Existing API key must match `Auth__ApiKey`. No outputs are overwritten. A failed or noncomparable pair yields exit code 2 after the report. No extra calls for repair or regrading. The pilot uses fixed model/provider/cap to match the existing E0 contract; broader model comparison comes later.

## Artifacts

- `run.json`: frozen input/rubric hashes, revision, model, cap, case provenance, expected maximum sends.
- `results.jsonl`: one row per completed pair; E0/E1/E2 attempts, raw paired atomic gRPC response, fragment provenance, selected/verified/unresolved units and model usage. E1/E2 phase latency is service-side, not separate RPCs; E2 latency includes E1. If interrupted mid-pair, already-flushed pairs remain, but the current pair may have incurred usage not represented on disk. Reconcile with OpenRouter activity; don't rerun blindly.
- `summary.json`: existing grade/task metrics for each method, same-route complete pairs, usage by phase and actual run total (E1 counted once), verification outcomes and timing. E2 cumulative usage is initial + verifier, not an extra expense on top of both. Missing RPC responses have unknown consumption. A failed verification can yield a conservative candidate but is excluded from complete comparable pairs. Raw page-level and atomic judgments still require independent human evaluation.
- `atomic-review.csv`: effective per-item decisions, credits, evidence IDs, explanations and empty human annotation fields. Join IDs to response fragments; no labels are invented. For the reference comparison, old provisional totals and criterion labels remain unchanged. Unit-level correctness metrics need reviewed unit labels. The summary does not claim probability calibration, supported-credit precision, or adaptive scheduler superiority.

Tests (offline fake HTTP only):

```powershell
dotnet test SGS.SemanticAnalysisTests --filter 'FullyQualifiedName~Atomic|FullyQualifiedName~PromptRunnerTests|FullyQualifiedName~GrpcEvaluationTests'
```

Existing test projects and baseline code remain in place. The integration test exercises the real RPC, DI, SK prompt and connector, and controlled HTTP wrapper using a deterministic handler; the handler is not evidence of semantic correctness. Run locally before spending tokens. The broader refactoring remains a separate story.
