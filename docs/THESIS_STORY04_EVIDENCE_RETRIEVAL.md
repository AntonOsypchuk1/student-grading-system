# Thesis issue #14 — Criterion-based evidence retrieval (experimental)

Baseline: `2e6bf8f39ec23690893eb64b8adedca9f6b7927c` (`main`).
This change is opt-in and does not alter existing service grading strategies, prompts,
extraction, gRPC contracts or the prepared snapshot schema. It builds on PR #29, including OCR fallback, diagram recognition, frozen blocks,
provisional criterion grades and evidence ablation. No additional NuGet packages are required.

## Method

- `IEvidenceRetriever` is a relevance-ranking abstraction, not a scoring provider.
- `full-document-v1` exposes all verified chunks and sends the original full,
  non-overlapping document text. It is an unbounded control, not a top-k ranker.
- `lexical-section-v1` tokenizes criterion descriptions, concept alternatives,
  chunk text and section names with Unicode letters/marks/numbers. It uses FormKC
  normalization, invariant lowercase, unique terms, inverse document frequency
  and a fixed section bonus. There is no stemming, embedding or synonym inference.

For query term set Q and N chunks, the ranking score is
`sum_{t in Q intersect body} (1 + ln((N+1)/(df(t)+1))) + 0.5 * sum_{t in Q intersect section} (1 + ln((N+1)/(df(t)+1)))`.
`df(t)` counts chunks containing t in their body. Only positive scores are ranked;
original chunk order breaks ties. The default k=4 is a starting value, not tuned.
Repeated words do not increase relevance. Negated claims may be relevant and
must still be judged semantically. Generic terms can introduce false matches.

The experiment selects top-k separately for each criterion, then sends the union
of selected chunks in original document order. This intentionally keeps one
unchanged RPC/pipeline per submission. It is not a per-criterion context injection
into the LLM provider: the criterionwise strategy still sees the same union for
all its criteria. Frozen block offsets allow overlapping excerpts to be merged
without duplicating their shared text. When any diagram chunk is selected, its
complete reconstructed block (including its uncertainty warning) is sent;
raw ranked IDs remain separate from effective context IDs. The actual rendered
context is measured. If the union is all chunks or saves no estimated context,
use the original full text. If any criterion has no lexical match, fall back to
full text; record the raw miss before fallback. No additional model call is made.
If the selected context exceeds the existing 100,000-character RPC limit, abstain
rather than truncate it. An unreadable submission or invalid source spans never
reaches grading.

Canonical source spans must reconstruct the chunk's text exactly and preserve
source ID, page, offsets, source kind and image ID when available. Block IDs and
source ranges are validated against the frozen blocks. The instrumented modes
require those blocks; prepare older snapshots again. Legacy mode is unchanged.
Diagram citations refer to a generated representation, not verified topology or
network behavior. LLM quote strings are
resolved **locally** to selected spans; original sources stay in the frozen
snapshot and are not overwritten. The unchanged RPC sends only the context text,
not source metadata. No source IDs are fabricated in prompts. Citation locations
are an experiment-side result, not yet exposed through the production API.
Multiple occurrences are retained. A quote crossing two canonical spans, a
whitespace-normalized mismatch, or a missing source is recorded as unresolved;
this conservative policy does not claim that an unresolved quote was fabricated.
A resolvable quote establishes location, not semantic correctness.

### Conservative experimental decision policy

New retrieval modes are limited to `llm-only-v1` and `llm-criterionwise-v1` to
avoid conflating retrieval with the known lexical scoring/fusion weaknesses.
`legacy` remains the default, and older commands continue to work. Explicit
retrieval modes force review for restricted context, partial extraction or an
unresolved quote, or a diagram reconstruction citation. A zero criterion score in restricted or
partially extracted context produces `NoScore` and teacher review; the raw
response is retained for analysis. A genuine zero from complete full-document
context is allowed. No lexical miss is converted into a grade. Nonzero grades
from incomplete context may also be wrong and remain provisional. `RiskIndicator`
remains the service heuristic; the experiment's review override does not calibrate
it and is visible in the attempt rather than rewriting the raw service response.

## Offline retrieval evaluation (no service/API key required)

Prepare the dataset once with OCR and diagram recognition enabled using the
existing `prepare` command. Run `ablate` if native and OCR-only snapshots are
needed. Compare retrieval modes within the same snapshot; do not mix profile
changes with retrieval changes. Each profile needs its own hash-bound passage
annotations. Existing provisional criterion grades and page hints are not
verbatim passage labels.

Create an annotation JSON by manually identifying relevant passages in the
snapshot's `submissions[].sources[].text`. Include positive evidence, relevant
incorrect statements and passages in different sections when appropriate. Use
UTF-16 code-unit offsets (C# string indices), not byte offsets. Example schema
(the placeholder hash/IDs/text must be replaced by real snapshot values):

```json
{
  "preparedSha256": "<sha256-of-exact-prepared-json>",
  "provenance": "Researcher passage annotations, not instructor grades",
  "criteria": [
    {
      "caseId": "case-id",
      "criterionId": "criterion-id",
      "passages": [
        { "sourceId": "page-source-id", "startOffset": 0, "length": 4, "text": "OSPF" }
      ]
    }
  ]
}
```

The command validates annotation hash, IDs and verbatim source offsets. Raw
ranking recall requires coverage by selected canonical spans. Effective recall
also recognizes whole blocks actually sent (full-document fallback or expanded
diagram blocks).
Gold passages should not include intervening whitespace omitted by the chunker;
otherwise even the unbounded chunk control can miss them. Criteria without
annotatable passages are not included in recall; count these separately as
unavailable/no evidence and report annotation coverage. Do not label absence of
extracted evidence as incorrect student work.

```bash
dotnet run --project SGS.Experiments -- retrieve \
  SGS.Experiments/experiments/prepared/routeros-pilot-v1.json \
  /path/to/passage-annotations.json /path/to/retrieval-k4.json 4
```

Repeat for k=2 and k=8 with different output files, not different snapshots. The
command refuses to overwrite an existing output. `RankedRecall` is recall@k
for the lexical ranker (unbounded recall for full); `EffectiveRecall` includes
union/fallback and must be reported separately. `ValidRankedChunks/RankedChunks`
is structural citation validity (undefined when the denominator is zero).
Micro-averaged recall = sum of recalled gold passages / sum of gold passages;
macro recall = mean of the per-criterion recalls. Deduplicate `Context` by case
and mode for context-size/latency summaries: the same per-case context is shared
across its annotated criteria. Stopwatch latency is local computation only;
repeat warmed runs before drawing latency conclusions.

## Live comparison (opt-in; potential model charges)

Use existing service configuration and one fixed actual model/provider and
pipeline; `ModelLabel` is descriptive metadata, not model configuration. Prefer
`llm-only-v1` for the first pilot to limit model calls. Configure the API key and
endpoint exactly as before. Use a small pilot and one repetition initially.
The existing environment mapping accepts these new settings:

```bash
export Experiment__Pipeline=llm-only-v1
export Experiment__Repetitions=1
export Experiment__RetrievalMode=full-document-v1
export Experiment__RetrievalTopK=4
export Experiment__OutputDirectory=experiments/runs/retrieval-full-01
dotnet run --project SGS.Experiments -- run

export Experiment__RetrievalMode=lexical-section-v1
export Experiment__OutputDirectory=experiments/runs/retrieval-lexical-k4-01
dotnet run --project SGS.Experiments -- run
```

Keep prepared path, model, endpoint, revision, rubric, generation settings and
repetitions fixed. Each `run.json` includes mode, k and prepared snapshot hash.
`results.jsonl` retains retrieval status, ranked and selected IDs, fallback
reason, estimated context tokens, retrieval latency, attempted RPC count, raw
response and resolved quote locations. `retrieval-summary.json` aggregates
context estimates, fallback count, review-related no grades, quote validity and
latency. Existing `summary.json` reports grading metrics by reference kind/work
type. Compare both all planned cases (failure/abstention rate) and matched scored
cases (MAE); retain synthetic/provisional references separately from teacher
references. Compare raw scoring differences separately from the conservative
review override. Do not use the old `compare` command for these live retrieval
runs; it is evidence replay, not a live controlled retrieval comparison.

Context token counts use the existing `Utf8TokenEstimator`. They are NOT
provider token usage and exclude prompt/rubric framing, output, retries and
repeated criterionwise calls. `RpcCalls` counts attempted RPCs, not LLM calls.
For issue #28, join provider-side actual input/output tokens, cost and request IDs
when available; do not infer billing from these estimates. Report failure rates,
quality, citation coverage and cost together, rather than optimizing only tokens.

## Verification

```bash
dotnet test SGS.ServicesTests/SGS.ServicesTests.csproj --filter FullyQualifiedName~EvidenceRetrievalTests
dotnet test SGS.ServicesTests/SGS.ServicesTests.csproj --filter FullyQualifiedName~Documents
dotnet test SGS.SemanticAnalysisTests/SGS.SemanticAnalysisTests.csproj
```

Regression fixtures cover deterministic ranking, multiple sections and criteria,
Unicode, source and frozen block validation, OCR and diagram citation identity,
diagram warning retention, overlapping chunks, provisional task comparisons, all three frozen ablation profiles,
retrieval misses, fallback recall, unreadable submissions, genuine and uncertain
zero scores, reduced RPC input and unresolvable quotations. They use synthetic sources and fake
service responses; they do not establish grading improvement or human validity.

The patch was prepared against the verified main commit. All original integration
hunk contexts were checked against the corresponding remote file lines. The
authoring environment lacked the .NET SDK and direct GitHub clone access; full
repository application, compilation, xUnit execution and real offline/live runs
remain required.
Do not close issue #14 based on this patch alone. Independent annotations on
actual frozen reports and provider-token instrumentation are outstanding.
