# Controlled PDF-input comparison in SGS (.NET)

## Purpose

Compare **real, original RouterOS laboratory PDFs** processed through the SGS extraction/OCR/diagram pipeline with the same PDFs submitted natively to the model API. The previous Python pilot is historical only; this experiment runs via `SGS.Experiments`, the authenticated gRPC service, and `OpenAnswerEvaluationPipeline`.

| Arm | Input |
| --- | --- |
| `sgs-full-text-v1` | Fresh `DatasetPreparer` / `DocumentProcessor` execution: iText extraction, Tesseract OCR, OpenCV diagram reconstruction and structure-aware chunking. All canonical blocks are sent in original order, with physical-page tags. No RAG selection. |
| `native-pdf-v1` | Original PDF bytes sent through `EvaluateDocument.pdf_content` to OpenRouter's `file-parser` with `engine=native`. No SGS-extracted text is sent to the model. |

Both use `llm-page-evidence-v1`, `PageRubricEvidenceProvider`, the existing weighted fusion and review policy. Both model calls use the same shared prompt, rubric, OpenAI GPT-4.1 Mini, provider restriction `openai`, temperature 0, JSON-object response, 4096 output tokens, and no application retries. Direct HTTP is confined to the evidence provider; it avoids translating the provider-specific PDF plugin through Semantic Kernel. Existing strategies and their Semantic Kernel execution remain unchanged. The mode is recorded separately from the common grading method. A malformed citation is flagged for review, not silently accepted as correct or used to discard an otherwise valid score. A missing/invalid grade still abstains. All results require teacher review; page existence does not prove semantic support.

## Run on the real dataset

From the repository root, with the original `lab1.pdf`–`lab4.pdf` present in `SGS.Experiments/experiments/datasets/submissions/` and the original `c-diagrams.json` in `experiments/prepared/retrieval-study-01/` (relative to `SGS.Experiments`). The command checks the old rubric and all source hashes before spending tokens, then performs a fresh extraction using the same OCR/chunking/diagram settings recorded in that snapshot. Local Tesseract paths come from existing experiment settings. The fresh extraction is saved independently; the original snapshot is never overwritten. The native arm remains runnable even if a particular document's fresh SGS extraction fails. This pilot limits each PDF to 3 MiB to stay inside the existing gRPC receive limit.

### Service terminal

Use the already-configured local OpenRouter and gRPC keys (never commit them):

```powershell
$env:SemanticKernelSettings__Provider = 'OpenRouter'
$env:SemanticKernelSettings__OpenRouter__Model = 'openai/gpt-4.1-mini'
$env:SemanticKernelSettings__OpenRouter__MaxTokens = '4096'
$env:SemanticKernelSettings__OpenRouter__RequireJsonObject = 'true'
# Set the local OpenRouter API key only if not already configured:
# $env:SemanticKernelSettings__OpenRouter__ApiKey = ...
# Keep Auth__ApiKey equal to Experiment__ApiKey.
dotnet run --project SemanticAnalysis.Service --launch-profile http
```

### Experiment terminal

```powershell
$env:Experiment__DatasetPath = 'experiments/datasets/routeros-pilot-v1.json'
$env:Experiment__PreparedPath = 'experiments/prepared/retrieval-study-01/c-diagrams.json'
$env:Experiment__OutputDirectory = 'experiments/runs/pdf-input-dotnet-01'
$env:Experiment__ModelLabel = 'openai/gpt-4.1-mini'
$env:Experiment__ServiceUrl = 'http://localhost:5042'
$env:Experiment__Repetitions = '1'
$env:Experiment__TimeoutSeconds = '600'
$env:Experiment__DelayBetweenRequestsMs = '3500'
$env:Experiment__Revision = (git rev-parse HEAD)
# Experiment__ApiKey must match the semantic service's Auth__ApiKey.
dotnet run --project SGS.Experiments -- compare-input
```

The explicit `compare-input` command makes at most eight billable model requests for the four-case pilot at one repetition. Cases are paired and arm order alternates. It does not run the Python comparison script. It refuses to overwrite a nonempty output directory. Do not increase repetitions until the first live results are inspected. Running the test projects alone does not call the paid API; the new gRPC tests use a deterministic HTTP handler solely for transport/validation regression tests.

```powershell
dotnet test SGS.SemanticAnalysisTests --filter 'FullyQualifiedName~PageInputGrpcTests'
dotnet test SGS.ServicesTests --filter 'FullyQualifiedName~PageInputComparisonTests'
```

## Outputs and interpretation

- `run.json`: source/snapshot/rubric provenance, settings, real preparation time, per-document extraction status, text-change indicator and original PDF hash.
- `prepared.json`: new SGS extraction; private experiment artifact.
- `results.jsonl`: actual gRPC attempts, raw protobuf response including provider/model, generation ID, finish reason, reported tokens/cost, citation issues and model output. No keys or submitted PDF bytes are stored in the response.
- `summary.json`: existing SGS metric groups plus per-arm score coverage, MAE, task MAE, page-label overlap, reported tokens/cost, model and RPC latency, measured workload time including local extraction, and paired accuracy on successful same-model/provider cases.
- `evidence-review.csv`: per-criterion model observations and provisional reference pages, with blank human correctness/review fields. Human review must verify actual support on the original pages.

Preparation time is measured once per dataset, including page tagging; the comparison separately reports RPC latency and total measured work (preparation + RPC, excluding preflight and intentional delays). For repeated grading, preparation is amortized. Missing usage/cost telemetry is explicitly counted; zero reported cost is not imputed for missing records. Native-file annotations or provider/model mismatch make an attempt non-comparable. The fixed model/provider restriction does not guarantee the provider uses an identical hidden deployment or deterministic inference. PDF-input support is requested explicitly; it is not an independent guarantee of perfect visual understanding.

The four reference scores are provisional, not teacher ground truth. Four paired documents at one repetition are a diagnostic pilot, not a statistically reliable conclusion about superiority. Do not compare MAE on different successful subsets without also reporting coverage and the paired metrics. Page-label overlap is only a proxy for evidence relevance. Keep runs private: raw model responses can reproduce student data. Report the previous Python pilot and this .NET experiment separately.
