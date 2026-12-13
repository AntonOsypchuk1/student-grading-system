# Native PDF table extraction probe (DP01)

This isolated .NET 9 console project tests Tabula 1.0.1 / PdfPig in lattice mode on the existing frozen validation dataset. It does not modify document processing, the grading context, the snapshot, or prompts. No OCR, model calls or credentials are needed.

From the repository root:

```bash
dotnet run --project tools/SGS.TableProbe -- \
  SGS.Experiments/experiments/datasets/exhaust-validation-v1.json \
  SGS.Experiments/experiments/prepared/exhaust-validation-v1.json \
  SGS.Experiments/experiments/prepared/table-probe-tabula-v2.json
```

Use a new output path on repeated runs. The probe checks the manifest and all PDF hashes against the existing extraction snapshot. Version 2 filters and normalizes raw candidates before reporting accepted tables. It retains raw candidate counts and payload sizes, candidate IDs, filter events, normalized cell strings, spanning/placeholder flags and PDF-coordinate bounds. Keep the original v1 report separately for audit. It does not merge cross-page tables, invent headers, fill empty cells, or expand merged cells. It also compares compact pipe-row and XML-wrapper UTF-8 sizes for identical content; these are **not model token counts**. Do not upload reports containing credentials to external inference services. The prepared directory is gitignored.

## Evaluation checklist

- Compare counts and locations against PyMuPDF's 45 line-based candidate regions: EX02=5, EX04=15, EX05=10, EX09=15; the other eight cases=0. Counts alone do not establish accuracy.
- EX02: distinguish PK/FK empty cells and retain duplicate DateKey entries.
- EX04/EX09: preserve row-to-value relationships and all four synthetic modifications (age 12, quantity below 1, 15%/25%, TN04).
- EX05: preserve 18 checklist rows, 16 Pass and 2 Fail, and inspect merged cells and page continuations.
- Check false positives from report furniture, lost cells, text in cells, multiline and merged cells, and page-level failures. Empty or unresolved cells must not become invented evidence.
- Inspect runtime and table-only markup bytes. For final integration, measure full serialized context and token estimates by model, replacing native table-region text rather than appending it twice. Preserve table/row IDs and source bounds internally and keep table fragments intelligible to compact verification.

Exit codes: 0 = report written with no parser exceptions, 2 = report written with recorded page/document exceptions; input/provenance errors abort. Success is not a claim that every table was extracted correctly.

## V2 filtering and normalization

- Reject unsupported single-row/single-column grids and remove an enclosing cell only when it matches the candidate bounds and contains all other physical cells. No institution-specific labels or case IDs are used.
- Split vertically disjoint row groups (gap > 2.5 PDF points); recompute bounds from retained cells. Preserve continuous full-width category rows.
- Remove only trailing synthetic zero-bound padding and consistently empty narrow interior columns (<= 2 PDF points, adjacent to both neighbors). Keep normal empty cells, nonempty narrow cells and spanning/placeholder flags. Normalize line endings and trim cell lines without changing their contents.
- Deduplicate only equal cell content, flags and nearly identical physical bounds on the same page (0.5 point tolerance). Reject unresolved overlapping grids instead of choosing conflicting evidence.
- These are conservative heuristics for ruled multi-row/multi-column native tables, not general table detection. Borderless tables, isolated single-row tables, nested grids, ambiguous overlaps and unusual spans may need another path. Rejected regions must retain their native text on later integration; this probe never changes the extraction snapshot.

Run dependency-free regression checks:

```bash
dotnet run --project tools/SGS.TableProbe -- --self-test
```

Then rerun the probe against the frozen dataset. Expected regression targets from offline replay of the v1 report: 52 raw candidates, 45 accepted regions (EX02=5, EX04=15, EX05=10, EX09=15), all four synthetic changes, 16 Pass/2 Fail and five category rows, no ambiguous overlaps. Counts are not proof of cell-level accuracy. Compare the full output with original PDFs before production integration. The raw and normalized byte counts are table payload measurements, not token counts.
