# Direct PDF vs SGS extraction: paired grading pilot

Base: PR #31, commit `2884bb90140d362a7fb93f7ae0c99492a7ddd799`.

## Question

Does custom SGS document processing (native text extraction, OCR and diagram reconstruction) improve grading compared with passing the original PDF to the same multimodal model? This is an input-representation ablation, not yet an evaluation of the final adaptive grading algorithm.

| Arm | Input | Model/transport |
| --- | --- | --- |
| `sgs-full-text-v1` | Every block from `c-diagrams.json` in its frozen order, with physical page tags added | OpenRouter Chat Completions, `openai/gpt-4.1-mini`, OpenAI provider only |
| `native-pdf-v1` | Exact original PDF bytes as a file content part, `file-parser` engine `native` | Same model and provider |

Both arms use one prompt, criterion scales and weights, JSON output contract, temperature 0, output budget, timeout and validation. No RAG, no quotation transcription, no second model, no application retries or fallback providers. Neither reference grades nor reference evidence pages are sent to the model. Native PDF support is requested explicitly; an API rejection is recorded, not silently converted to a third-party OCR request. Native support has not been live-tested on this route yet.

The runner uses Python as an isolated research harness alongside the existing embedding scripts. Both arms call the same API directly rather than using different gRPC and HTTP paths. No change to the .NET runtime, existing grading strategies, prepared data or embeddings is required.

## Run

From the repository root, Python 3.10+:

```powershell
python -m pip install -r SGS.Experiments/scripts/requirements-pdf-comparison.txt
python -m unittest discover -s SGS.Experiments/scripts -p test_compare_pdf_input.py
python SGS.Experiments/scripts/compare_pdf_input.py
```

The third command performs offline preflight only. Defaults are `SGS.Experiments/experiments/prepared/retrieval-study-01/c-diagrams.json` and `SGS.Experiments/experiments/datasets/` (which contains `submissions/lab1.pdf` through `lab4.pdf`). Use `--prepared` and `--pdf-root` to override paths. All source PDF SHA-256 hashes must match the snapshot; block contents and UTF-16 source offsets are checked, and page tags are derived from source metadata. No new extraction is performed. The expected frozen snapshot hash is `9757ca7442d2faf87a2ccf21ea0dc362942dff512d6a47dbc339b1af6c1c7f65`.

To run the paid pilot, use your existing OpenRouter key. If necessary, set it without typing it directly into command history:

```powershell
if (-not $env:OPENROUTER_API_KEY) {
    $env:OPENROUTER_API_KEY = [System.Net.NetworkCredential]::new('', (Read-Host 'OpenRouter API key' -AsSecureString)).Password
}
python SGS.Experiments/scripts/compare_pdf_input.py --execute
```

Default: four cases, one repetition, eight requests, 4096 output tokens/request, alternating arm order. The direct PDF path also incurs input/vision token costs. The output budget is not a dollar limit; use a dedicated credit-limited OpenRouter API key if a hard account-side spend limit is needed. No paid calls happen without `--execute`. Optionally test a single pair first with `--case routeros-lab04-firewall --output SGS.Experiments/experiments/runs/pdf-smoke-01 --execute` (two paid calls); report it separately from the complete pilot. A run's output directory must not exist. Use a new `--output` for any rerun. Do not use an OpenRouter preset that modifies the prompt or adds tools/plugins.

## Outputs and interpretation

`SGS.Experiments/experiments/runs/pdf-input-comparison-01/`:

- `run.json`: dataset and script hashes, Git revision, model, provider preference, prompt hash, configuration and case manifest.
- `results.jsonl`: one line per attempt; raw model output, weighted score, criterion scores, observations and page references, reference labels, actual provider/model, generation ID, finish reason, usage, elapsed time and any failure.
- `summary.json`: per-arm valid candidate-grade coverage, MAE/bias, criterion MAE, citation-format counts, reference-page overlap, token/cost totals as reported by OpenRouter, latency, and matched-pair grade/criterion errors. Compare matched-pair MAE only on both valid candidate grades with matching actual model and expected provider. Do not hide failed attempts; the coverage denominator is all attempted cases. Missing cost records are not zero-cost calls; reconcile with OpenRouter Activity CSV by generation ID. Reported latency excludes offline SGS extraction because the snapshot is precomputed, so it is not end-to-end extraction-plus-grading latency.
- `evidence-review.csv`: inspect every observation against its original PDF page. Enter `supported`, `partially-supported`, `unsupported`, or `unclear` in `humanEvidenceVerdict` and explain the reason. Page-range validity and overlap with provisional reference pages are not evidence correctness. All candidate grades are provisional and require human review; citation-format issues do not erase structurally valid scores in either arm. Missing/duplicate criterion IDs, out-of-range scores, truncated output or API errors yield no candidate grade.

These local outputs contain student material and should remain private. The repo already ignores `experiments/runs/`. Only send documents to the external model when you are authorized to do so. Raw responses must not be committed to a public repo.

## Decision after the pilot

Compare coverage, paired grade and criterion errors, manually verified evidence, reported costs and latency. The four reference grades are researcher-provisional, not independently verified teacher labels. A single four-case run is diagnostic, not proof of generalization. If native PDF performs better, keep the extraction pipeline as a comparison baseline and prioritize native input for the final adaptive strategy; if SGS extraction performs better, use the measured evidence to justify it. No further extraction/RAG work is needed until the result is known. The thesis's adaptive risk algorithm still requires its own evaluation.

## API references

- PDF input format and native engine: https://openrouter.ai/docs/guides/overview/multimodal/pdfs
- Model: https://openrouter.ai/openai/gpt-4.1-mini
- Provider routing: https://openrouter.ai/docs/guides/routing/provider-selection

## Offline verification

Six deterministic unit tests exercise PDF hash/UTF-16 checks, equal model/prompt/rubric, correct native payload, weighted scoring, invalid score handling, citation failure separation, output-limit behavior and matched-pair metrics. The preflight also ran against all four actual PDFs and the frozen snapshot (32 pages; 23 rubric criteria). No live model calls or .NET changes were performed.
