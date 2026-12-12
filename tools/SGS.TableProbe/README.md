# Native PDF table extraction probe (DP01)

This isolated .NET 9 console project tests Tabula 1.0.1 / PdfPig in lattice mode on the existing frozen validation dataset. It does not modify document processing, the grading context, the snapshot, or prompts. No OCR, model calls or credentials are needed.

From the repository root:

```bash
dotnet run --project tools/SGS.TableProbe -- \
  SGS.Experiments/experiments/datasets/exhaust-validation-v1.json \
  SGS.Experiments/experiments/prepared/exhaust-validation-v1.json \
  SGS.Experiments/experiments/prepared/table-probe-tabula-v1.json
```

Use a new output path on repeated runs. The probe checks the manifest and all PDF hashes against the existing extraction snapshot. It retains all detected candidates, including possible false positives; does not merge cross-page tables, invent headers, fill empty cells, or expand merged cells. The report retains raw cell strings, spanning/placeholder flags and PDF-coordinate bounds. It also compares compact pipe-row and XML-wrapper UTF-8 sizes for identical content; these are **not model token counts**. Do not upload reports containing credentials to external inference services. The prepared directory is gitignored.

## Evaluation checklist

- Compare counts and locations against PyMuPDF's 45 line-based candidate regions: EX02=5, EX04=15, EX05=10, EX09=15; the other eight cases=0. Counts alone do not establish accuracy.
- EX02: distinguish PK/FK empty cells and retain duplicate DateKey entries.
- EX04/EX09: preserve row-to-value relationships and all four synthetic modifications (age 12, quantity below 1, 15%/25%, TN04).
- EX05: preserve 18 checklist rows, 16 Pass and 2 Fail, and inspect merged cells and page continuations.
- Check false positives from report furniture, lost cells, text in cells, multiline and merged cells, and page-level failures. Empty or unresolved cells must not become invented evidence.
- Inspect runtime and table-only markup bytes. For final integration, measure full serialized context and token estimates by model, replacing native table-region text rather than appending it twice. Preserve table/row IDs and source bounds internally and keep table fragments intelligible to compact verification.

Exit codes: 0 = report written with no parser exceptions, 2 = report written with recorded page/document exceptions; input/provenance errors abort. Success is not a claim that every table was extracted correctly.
