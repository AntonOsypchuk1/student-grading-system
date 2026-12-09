# Semantic evidence retrieval — experimental extension of Issue #14

Base: `back/04-evidence-retrieval`, commit `d207b7e73abfb5a6c18fcd484b92cdd53d84b221`.

## Goal and scope

Test dense semantic retrieval against the unchanged full-document and lexical controls on the frozen RouterOS OCR/diagram snapshot. This is an experiment, not a claim that embeddings outperform lexical retrieval. The existing context union, source validation, diagram expansion, fallback and review rules are unchanged. No vector database, remote embedding endpoint, hybrid rank fusion, or production API changes are needed for this iteration.

## Architecture

- `prepare_embeddings.py` generates vectors locally on CPU from canonical chunk text (and section path) and rubric criterion description plus concept alternatives. It does not consume passage annotations or reference grades. Model revision, input format, model token limits, maximum observed input length, package versions, dimensions, inference latency and SHA256 of the exact prepared bytes are recorded. The script rejects truncation and refuses to overwrite artifacts.
- `IEvidenceVectorIndex` provides asynchronous scoped replace and search operations. `InMemoryEvidenceVectorIndex` normalizes vectors and performs exact cosine ranking with stable chunk-ID tie breaks. A future database adapter must apply the scope filter before top-k, match dimensions and scoring semantics, return valid IDs/scores, and enforce tenant/authorization boundaries separately. The scope combines prepared hash, embedding artifact hash and case ID, so even reused document/criterion IDs cannot mix across cases or embedding models. This experiment uses sequential index operations, not a concurrent multi-tenant production service.
- `SemanticRetrievalPreparation` loads/validates the embedding artifact, checks exact case/chunk/query ID sets, precomputes top-k rankings asynchronously and records preparation/search timing. The adapter can be injected as the optional `index` parameter. `SemanticEvidenceRetriever` maps IDs back to original chunks; stale query/document contents or foreign hits are rejected. The existing synchronous `IEvidenceRetriever` remains intact without sync-over-async. There is no live embedding provider yet: the experiment uses the file boundary.
- The same `EvidenceContextSelector` handles all three modes, including source citations and diagram integrity. For grading, context remains the union of per-criterion selections, not independently injected per criterion. Cosine similarity is a relevance score, not correctness or calibrated confidence. Dense ranking may retrieve irrelevant chunks and does not resolve evidence sufficiency.

## Run (PowerShell, repository root)

Use Python 3.11 or 3.12 with local model downloads enabled. First run downloads public model weights and dependencies; inference runs locally. Default candidate is the compact multilingual E5 model (`intfloat/multilingual-e5-small`), 384 dimensions, with query/passage prefixes. BGE-M3 (`BAAI/bge-m3`) is an optional larger second candidate. Use a separate artifact for each model. The model revision is resolved to a commit SHA; specify `--revision <recorded SHA>` to reproduce it.

```powershell
py -3.11 -m venv .venv-embeddings
$python = '.\.venv-embeddings\Scripts\python.exe'
& $python -m pip install -r SGS.Experiments/scripts/requirements-embeddings.txt
$root = 'SGS.Experiments/experiments/prepared/retrieval-study-01'
& $python SGS.Experiments/scripts/prepare_embeddings.py `
    "$root/c-diagrams.json" "$root/embeddings-e5-small.json"
```

If the model rejects an input for length, use BGE-M3 instead of truncating or modifying the frozen snapshot:

```powershell
& $python SGS.Experiments/scripts/prepare_embeddings.py `
    "$root/c-diagrams.json" "$root/embeddings-bge-m3.json" --model BAAI/bge-m3
```

Do not regenerate the dataset or annotations. Keep the embedding artifact with the experimental data (it may encode student content); don't commit it to a public repository.

```powershell
dotnet build SGS.sln
dotnet test SGS.ServicesTests/SGS.ServicesTests.csproj --filter "FullyQualifiedName~EvidenceRetrievalTests"
foreach ($k in @(2, 4, 8)) {
    dotnet run --project SGS.Experiments -- retrieve `
        "$root/c-diagrams.json" "$root/annotations.json" `
        "$root/retrieval-e5-k$k.json" $k "$root/embeddings-e5-small.json"
    if ($LASTEXITCODE -ne 0) { throw "Retrieval failed at k=$k" }
}
```

The optional fifth argument after `retrieve` enables the semantic comparison. Without it, the original two-mode benchmark still works. With 23 annotated criteria, each result contains 69 rows (three methods). `semantic` metadata records the artifact and preparation/search times. The benchmark itself does no embedding inference and makes no grading RPCs. `context.retrievalLatencyMs` for semantic is only selection/assembly from prepared rankings; do not compare it to lexical ranking time as end-to-end latency. Report one-time embedding inference, model loading/download (not currently measured), index preparation and search separately. For online cost a new document also needs embeddings.

## Analysis

Compare ranked and effective micro/macro passage recall, zero-evidence criteria, all-evidence criteria, structural validity, token reduction and fallbacks. Sum context sizes once per `(caseId,mode)` rather than once per criterion. Compare at similar context budgets, not just equal k. Confirm original lexical and full recall and token estimates are reproduced. Prior engineering targets: 90% ranked recall, 95% effective recall, 30% estimated context reduction, 100% structural validity. These are preliminary project targets, not scientific standards; if none meets them, do not claim success. Keep full-context grading as the control. Test unseen submissions before generalizing; current AI-assisted relevance annotations are provisional. No graded LLM outcome has been measured by this offline benchmark.

## Live experiment (only if offline results justify it)

Use existing service configuration, fixed model, `llm-only-v1`, one repetition, same prepared snapshot. `Experiment__EmbeddingPath` is resolved relative to the project configuration directory. Set `Experiment__RetrievalMode=semantic-dense-v1`, `Experiment__RetrievalTopK=<chosen k>`, `Experiment__EmbeddingPath=experiments/prepared/retrieval-study-01/embeddings-e5-small.json` and a new output directory. `run.json` records the embedding metadata. Compare against full and lexical using the same model and extraction profile. No need to modify gRPC. No production vector storage until evidence justifies it.

## Verification and limitations

The local patch was prepared against GitHub commit above. Python syntax and actual frozen-input collection/label isolation were checked using the provided snapshot (167 chunks, 23 queries). No real embedding weights or .NET SDK are available in the authoring environment; compilation, xUnit execution and semantic measurements require the user's machine. No actual semantic recall or accuracy is claimed. No remote branches, issues, or board items were changed.
