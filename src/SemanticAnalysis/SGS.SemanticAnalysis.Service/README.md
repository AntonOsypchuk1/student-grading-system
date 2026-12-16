# Standalone document evaluation

Production scope: atomic evidence judgments, deterministic scoring and adaptive verification. `EvaluateAtomicDocument` is the live grading RPC; `EvaluateDocument` remains available for the E0 page-evidence baseline. `EvaluateCriteria` and `GenerateSummary` are retired and return `Unimplemented`.

The historical criterion and lexical strategies below are disabled by default. To reproduce older research runs, explicitly set `Research__EnableLegacyEvaluation=true` in the semantic service environment (or the corresponding appsettings entry). This does not re-enable the retired compatibility RPCs. Keep this setting disabled for production.

```mermaid
flowchart TD
    G["gRPC adapter"] --> P["Pipeline dispatcher"]
    P --> L["LLM rubric evidence"]
    P --> C["Concept mention evidence"]
    L --> F["Adaptive fusion"]
    C --> F
    F --> R["Risk and review policy"]
```

## Component boundaries

- `SGS.SemanticAnalysis.Core` owns evaluation, verification, scoring, risk, internal validators, prompt runners and model integrations.
- `SGS.SemanticAnalysis.Service` owns hosting, RPC authentication, mappings, transport validation and configuration. It registers validators from both assemblies.
- `SGS.SemanticAnalysis.Contracts` owns protobuf generation; Core still uses its model-call diagnostics types for compatibility.
- `SGS.SemanticAnalysis.Client` exposes `ISemanticAnalysisClient` with typed methods for all four RPCs. It depends on Contracts, not Academic or the host. Academic uses the atomic RPC. The legacy client and contract members remain only for compatibility with historical callers.
- Academic API registers the client through `AddSemanticAnalysisClient`, using the existing endpoint and API-key configuration. The research CLI retains its explicit endpoint validation, deadlines and authentication policy.
- The three active atomic YAML prompts remain in `Prompts/`. Four historical templates are preserved unchanged in `Prompts/Legacy/` for research provenance. The legacy summary template is not callable. The Core loader uses the host-provided `IHostEnvironment.ContentRootPath`.

Run from the repository root:

```sh
dotnet test tests/SGS.SemanticAnalysisTests/SGS.SemanticAnalysisTests.csproj
dotnet run --project src/SemanticAnalysis/SGS.SemanticAnalysis.Service/SGS.SemanticAnalysis.Service.csproj
```

Configure `Auth__ApiKey`, the provider pools, and optionally `SemanticKernelSettings__Language=ua`. Select a provider with `SemanticKernelSettings__Provider=AzureOpenAI`, `OpenAI`, or `OpenRouter`. Configure the selected provider's `Model`, `Endpoint`, and `ApiKey` under `SemanticKernelSettings__AzureOpenAI__*`, `SemanticKernelSettings__OpenAI__*`, or `SemanticKernelSettings__OpenRouter__*`. Authenticate gRPC calls with `x-api-key`. The existing launch profile supplies the local ports; use TLS for remote hosting.

For historical research only (enable the research setting above), import `src/SemanticAnalysis/SGS.SemanticAnalysis.Contracts/Protos/semantic_analysis.proto` in Postman and invoke `EvaluateDocument`:

```json
{
  "documentText": "Independent encoding enables fast vector similarity retrieval.",
  "question": "Explain how a bi-encoder retrieves documents.",
  "maxScore": 10,
  "criteria": [{
    "id": "mechanism", "description": "Explain independent encoding and vector similarity.",
    "maxScore": 10, "weight": 1,
    "concepts": [
      {"id": "encoding", "alternatives": ["independent encoding", "encoded independently"], "required": true},
      {"id": "similarity", "alternatives": ["vector similarity"]}
    ]
  }]
}
```

Each criterion has its own scale; provider scores normalize to [0,1]. Relative criterion weights normalize by their sum. Fusion uses `alpha = 0.8 - 0.3 * abs(LLM - coverage)` and `H = alpha * LLM + (1-alpha) * coverage`. Total grade scales the weighted mean to request `maxScore` (default 100).

Risk is `0.6 * mean(disagreement) + 0.4 * anyMissingRequiredConcept`. Missing required concepts, a prompt retry, risk ≥ 0.3 or any criterion disagreement ≥ 0.5 force review. Provider failure returns risk 1, review required and an **absent score**, never a fabricated zero grade.

This is a rule baseline: concept mentions do not prove correctness, detect negation or establish semantic equivalence. Quotes establish provenance, not factual accuracy. Risk and thresholds are uncalibrated; no probability or grading-quality improvement is claimed. Live-model validation remains pending.

Extension: implement/register another `IEvaluationPipeline` with a unique name and its own providers/strategies; select it through request `pipeline`. Add providers through `IGradingEvidenceProvider`; replace `IGradeFusionStrategy` and `IRiskEstimator` independently. Required sources and fusion are specific to `open-answer-v1`; new work types should define their own composition.

Verified: 32 deterministic tests (including gRPC transport and the real connector with a fake HTTP model), existing client build, and publish-time prompt inclusion. No live-model quality experiment has been run.
