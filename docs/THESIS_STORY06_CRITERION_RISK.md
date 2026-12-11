# Story 06 — Criterion-level risk indicators (issue #17)

## Scope

Expose the existing atomic uncertainty indicators at criterion level without modifying grading, verification scheduling, model requests or the mandatory teacher-review policy. This is the first implementation step, not a calibrated probability model.

For criterion c, with item points p_i, criterion maximum P_c, item uncertainty u_i, document-scale effective credit w_i, and document maximum M:

- Local indicator: R_c = sum_i (p_i / P_c) * u_i, bounded to [0,1].
- Document-risk contribution: D_c = sum_i (w_i / M) * u_i.
- Document indicator stays unchanged: min(1, sum_c D_c), up to floating-point rounding.
- Effective and unresolved credit are expressed on the document score scale.
- Maximum item uncertainty and the critical-conflict flag prevent a high-uncertainty, low-credit item from being hidden by the mean. Critical conflict means a critical item with uncertainty 1, not independently established factual contradiction.

The existing `CreditRiskEstimator` calculates both levels. `AtomicCriterionResult.risk` is an additive protobuf message present for scored E1/E2 results. Historical results do not have this field. `RequiresReview` remains true. Scores, prompts, method versions, and selection rules are unchanged. The existing experiment runner exports the enriched protobuf response without another LLM call.

## Offline replay

```powershell
python SGS.Experiments/scripts/replay_criterion_risk.py SGS.Experiments/experiments/runs/atomic-comparison-compact-01/results.jsonl SGS.Experiments/experiments/runs/criterion-risk-01/report.json
python -m unittest discover -s SGS.Experiments/scripts -p test_replay_criterion_risk.py
```

The replay reconstructs the local indicator using effective credit proportions (equivalent to raw points within each criterion), validates the aggregate against the reported risk and checks exported risk fields if present. It records normalized absolute grade errors and descriptive tie-aware rank AUC and review-coverage curves for >=10 and >=20 percentage-point errors. Missing or noncomparable pairs are recorded separately, not treated as successful zero-risk evaluations. Output excludes student evidence text. The script does not select a production threshold.

## Pilot finding

The compact verification pilot has 4 submissions and 23 criterion comparisons per phase. In E2, four criterion errors are >=10 normalized points and two are >=20. Local risk rank AUC is 0.513 and 0.500 respectively. Maximum item uncertainty yields 0.592 and 0.452. These are descriptive results on provisional labels, not a statistically validated improvement. Lab 3's reset criterion has a 75-point normalized error yet indicator 0.4375, tied with many correct criteria. The document indicator also ties Lab 3 with error-free Labs 1 and 2. There are no document errors >=20, so AUC at that threshold is undefined.

Aggregation provides traceability but does not make uncertainty predictive. The remaining work is to distinguish extraction limitations, missing/contradictory proof and false positive support, add useful risk signals, compare against the present heuristic, and validate on independently reviewed cases. Do not tune a threshold on these four development submissions or represent the indicator as the probability of error. No automatic grade acceptance is enabled.
