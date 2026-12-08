# RouterOS pilot: task-completion review and controlled evidence ablation

## Reference protocol

The four real lab PDFs have no confirmed numerical teacher grades. `routeros-pilot-v2.json` preserves the v1 questions, rubrics, concepts, criteria weights and PDF paths, but adds 23 **provisional** task-level reference scores. They were proposed with AI assistance after visual review of the original PDF pages, not extracted OCR. They measure demonstrated completion, not competence or an official pass/fail outcome. A score below maximum often means missing evidence rather than proven failure. All page numbers are physical PDF pages (1-based).

| Lab | Reference (/100) | Main uncertainty |
|---|---:|---|
| 1 Console | 100 | CHR import inferred from functioning instance; RoMON discovery meets rubric |
| 2 Static routing | 100 | Reset corroborated by report, configurations and screenshots; correct results including external ping |
| 3 OSPF | 82.5 | Only one reset example; intermediate interface assignments differ from later routing table; no remote external-route or Internet ping evidence |
| 4 Firewall | 84.5 | Interface assignment uncertainty; no Internet ping; forward accept precedes drop, and final placement of demo rule is not shown |

Lab 3/4 reuse significant evidence; they are not independent students. The two identical Net_E/F templates in the assignment are treated as an ambiguity; distinct working /24 networks are conditionally accepted. Lab 4 p.9 shows before/after and reverse-direction ping, but p.7–8 shows an unconditional forward accept preceding the later drop. The reference grants partial credit for tests and flags the causal explanation for review. No official pass threshold is assumed.

**Before model calls:** the author/reviewer should inspect each `reference.criteria` score/note/pages, correct disagreements based on the original PDF only, and freeze the manifest. Prefer a second independent reviewer if practical. Do not tune reference labels after inspecting predictions. Keep v1 and the approved v2 as separate versions. Reference scores and reviewer notes are not transmitted to the grading service.

## Experiment A/B/C

| Profile | Evidence sent to the same pipeline |
|---|---|
| A native | Native PDF text only |
| B OCR | Native text + recognized screenshot text (sparse fallback enabled) |
| C diagrams | Exactly B + experimental diagram reconstructions |

Do not independently re-extract B and C. Prepare C once, then `ablate` filters the original canonical blocks and regenerates chunks from the retained blocks. It keeps ordering, IDs, PDFs, native text and OCR text fixed. All four image-bearing documents are still partial: OCR and reconstructed graphs cannot guarantee complete visual understanding. A/B/C run the *full document* RPC, not retrieval, so chunking is frozen for later RAG experiments but not the variable here.

### 1. Prepare once (PowerShell, from repository root)

The existing `appsettings.json`/`.env` configuration still supplies tessdata and service details. Environment overrides below are process-local. Use a fresh folder name for reruns; files are never overwritten.

```powershell
$env:Experiment__DatasetPath = 'experiments/datasets/routeros-pilot-v2.json'
$env:Experiment__PreparedPath = 'experiments/prepared/routeros-v2/c-diagrams.json'
$env:Experiment__ExtractionMode = 'ocr'
$env:Experiment__EnableDiagramRecognition = 'true'
$env:Experiment__Ocr__Languages = 'eng'
$env:Experiment__Ocr__PageSegmentationMode = '6'
$env:Experiment__Ocr__ImageScaleFactor = '2'
$env:Experiment__Ocr__ConvertToGrayscale = 'false'
$env:Experiment__Ocr__FallbackToSparseText = 'true'
dotnet run --project SGS.Experiments -- prepare
if ($LASTEXITCODE -ne 0) { throw 'Preparation failed' }
$env:Experiment__OutputDirectory = 'experiments/prepared/routeros-v2/ablations'
dotnet run --project SGS.Experiments -- ablate
if ($LASTEXITCODE -ne 0) { throw 'Ablation failed' }
```

Check `c-diagrams.json`, `ablations/native.json`, `ablations/ocr.json`, `ablations/ablation.json`. The latter records the parent and child SHA256 values. Check identical manifest and source SHA256 values, whether graph sources contain actual connections, and OCR source counts. The prior prepared JSON lacks `blocks`; prepare again with this version. Neither command calls any model.

### 2. Run a paired pilot

Use one fixed actual model/provider configuration in SemanticAnalysis.Service. `ModelLabel` only records that choice; it does not configure the LLM. Keep service revision, sampling settings, rubric, delay and scoring pipeline fixed. Use one repetition first (12 case evaluations); for the measured pilot use 3 with a new run tag (36 case evaluations, potentially more model requests due to retry). Do not run if screenshots contain non-demo credentials or private information you cannot send to your configured provider. Start the semantic service first; configure `Experiment__ApiKey` locally if required.

```powershell
$env:Experiment__Pipeline = 'agreement-hybrid-v1'
# Set Experiment__ModelLabel to the actual fixed service model in appsettings/.env.
$env:Experiment__Repetitions = '1'
$env:Experiment__Revision = (git rev-parse HEAD)
$tag = 'smoke-01'
$profiles = [ordered]@{
  'a-native' = 'experiments/prepared/routeros-v2/ablations/native.json'
  'b-ocr' = 'experiments/prepared/routeros-v2/ablations/ocr.json'
  'c-diagrams' = 'experiments/prepared/routeros-v2/c-diagrams.json'
}
foreach ($profile in $profiles.Keys) {
  $env:Experiment__PreparedPath = $profiles[$profile]
  $env:Experiment__OutputDirectory = "experiments/runs/routeros-v2/$tag/$profile"
  dotnet run --project SGS.Experiments -- run
  if ($LASTEXITCODE -ne 0) { throw "Run failed: $profile" }
}
```

`agreement-hybrid-v1` is a fixed starting strategy, not a declared winner. If using a different strategy, declare it before running all three profiles. Use the exact same model ID/provider route, not a moving free-model alias when a fixed model is available. If calls fail or rate limits differ, retain failed results and report them; don't silently substitute a different model or rerun only weak scores.

### 3. Compare and interpret

Keep each `run.json`, `results.jsonl` and `summary.json`, plus all prepared files and the ablation manifest. Pair by case ID and repetition. Compare MAE (percentage points against provisional totals), task MAE (each criterion normalized to its own maximum, macro-average), task coverage (`comparedTaskAttempts / labeledTaskAttempts`), signed bias, repeated score range, latency and failure rate. Compare MAE on the common successful pairs as well as coverage on all attempts, so failures cannot make one profile look artificially accurate.

Each result contains `criterionComparisons` with criterion ID, maximum, reference and model score in rubric points. Missing, duplicate or out-of-range predicted criterion scores remain null. Scores and reference notes are separate from the actual service response; inspect its evidence explanations, risk factors and review flags to locate false positives (e.g. lab 4 unreachable drop), false negatives (e.g. OCR-damaged successful commands), and unsupported conclusions. For topology specifically, inspect the five graph candidates and assess whether they improve evidence about the student's actual topology rather than recognizing only the example in the assignment. No calibration or population inference is justified with four related submissions; repetitions measure repeatability, not independent cases.

After this pilot, freeze the selected representation, compare grading strategies on identical prepared evidence (including offline fusion replay where supported), and only then compare models using the same chosen strategy. Add controlled omitted/incorrect task variants and independently assessed work from other courses before claiming broader grading validity.
