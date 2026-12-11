# Story 06.3 — Budget-aware criterion review (issue #17)

Prerequisites: criterion-risk v1 and evidence-risk v1 patches. The policy is advisory, not selective automatic grading. No changes to scoring, verification scheduling, prompts or provider calls. `RequiresTeacherReview` remains true.

## Policy

A teacher can request an advisory count of criteria to review per submission using optional `criterion_review_budget` (uint32, zero requests mandatory-only). Omission disables the plan. Scored passes without a failure return `criterionReviewPlan` with the version, requested and recommended counts, mandatory count, budget overflow and the complete ordered criterion list. Failed or unscored passes have no plan and still require teacher review. A recommendation is not a change to the score. Nonrecommended criteria remain unvalidated.

Mandatory review: critical conflict or any unresolved credit. Include all mandatory criteria even if their count exceeds the requested budget. Order mandatory first, critical conflict first within that set, then descending local evidence-risk indicator, descending evidence-risk contribution to the document, then ordinal criterion ID. Round the two ranking keys to 10 decimal places to group numerical noise; report unrounded risk. The budget is capped at the number of criteria, but the original requested count is preserved. All ranking signals are available without reference labels or new model inference. The local risk ranking is the experimental candidate; document-impact-first ranking is an offline comparison, not a fitted choice.

## Offline replay

Use the previously generated evidence-risk studies. They retain input/result and rubric snapshot hashes. The new report adds the SHA-256 of the exact evidence-risk input. For each document with n criteria, requested budget is ceil(f*n) for f = 0, .25, .5, .75, 1. Use actual selected counts and include mandatory overflow. Compare original risk, evidence-aware local risk, and evidence-aware document-impact-first with the same mandatory safeguards. Evaluate error capture at normalized criterion absolute errors >=10 and >=20, residual MAE on unreviewed labeled criteria, and the fraction of summed absolute normalized errors included in the queue (not actual teacher corrections or measured teacher time). Missing reference grades are excluded from error metrics but not selection. Keep E1/E2 and full/compact runs separate; no pooling or threshold fitting. Deterministic tie-breaking uses impact and criterion ID, never reference grades.

```powershell
python -m unittest discover -s SGS.Experiments/scripts -p 'test_*risk.py'
python -m unittest discover -s SGS.Experiments/scripts -p 'test_evaluate_criterion_review.py'
python SGS.Experiments/scripts/evaluate_criterion_review.py path/to/evidence-risk-study.json path/to/criterion-review-study.json
dotnet test SGS.SemanticAnalysisTests
```

## Development results (verified pass, 23 criteria / four documents per run)

| Requested fraction | Actual review count | Full: original / evidence, severe captured (of 3) | Compact: original / evidence, severe captured (of 2) |
|---|---:|---:|---:|
| 0 | 4 full / 3 compact | 1 / 1 | 0 / 0 |
| 25% | 8 | 1 / 2 | 0 / 1 |
| 50% | 13 | 2 / 2 | 1 / 1 |
| 75% | 19 | 3 / 3 | 2 / 2 |
| 100% | 23 | 3 / 3 | 2 / 2 |

At 8/23 (34.8%) review, compact evidence-aware ranking reduces residual criterion MAE from 7.92 to 2.92 and captures the 75-point reset error. It still misses the 20-point firewall connectivity error. At 19/23 (82.6%) review all severe errors are included, but one >=10-point error remains in each run. Document-impact-first captures fewer severe errors at 8 and 13, and all >=10-point errors at 19; do not select a production policy from these small in-sample results. The 25% requested budget rounds to 2 criteria per document (34.8% actual). This is not a demonstrated reduction in teacher effort, automatic coverage, or calibrated probability. Independent reference labels and unseen documents are required before automatic acceptance or threshold claims. No further paid calls needed for this study.
