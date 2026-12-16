# Semantic evaluation service

The service supports two evaluation RPCs:

- `EvaluateAtomicDocument`: E1 (atomic evidence and deterministic scoring), optionally followed by E2 (adaptive verification and risk assessment). This is the application grading path.
- `EvaluateDocument`: the E0 page-evidence research baseline, `llm-page-evidence-v1`, with either page-tagged text or a native PDF. This always requires review and is not used for live grading.

The three atomic prompt templates in `Prompts/` are packaged with the service. E0 uses the versioned `PageInputContract` prompt, not a YAML template.

Historical rubric, lexical and hybrid implementations and compatibility RPCs have been removed. Their original sources and experiment results remain available in Git history, including revision `039a24ffc8f3aadef8c138c9610f4cd5477a29d1` immediately before removal. No configuration flag can re-enable them in this version.

## Validation

Run `dotnet test tests/SGS.SemanticAnalysisTests/SGS.SemanticAnalysisTests.csproj` from the repository root. `PageInputGrpcTests` and `AtomicGrpcIntegrationTests` cover the retained endpoints with fake HTTP model responses. The `compare-atomic` and `compare-input` commands in SGS.Experiments.Cli reproduce the retained experiments using explicit model routing and prepared evidence.
