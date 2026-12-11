# Story 06.2 — Evidence-aware risk signals (issue #17)

Prerequisite: criterion-risk v1 patch. This is a shadow diagnostic, not a new grading method or calibrated probability. Preserve the original uncertainty, priority, score, verification selection and mandatory review policy.

For an effectively Supported item belonging to an explicit distinct-evidence group, set g=1 if it lacks an exact distinct proof and does not have full-context verification agreement (the existing `verification_agreement` risk factor); otherwise g=0. Compact agreement does not remove the flag. The candidate indicator uses u' = u + 0.25*(1-u)*g. The fixed 0.25 is exploratory and is not fitted to data; a proof span or full-context agreement does not guarantee correctness. Aggregate using the existing criterion point proportions and document effective credits. Export `evidenceRiskIndicator`, `evidenceRiskContribution` and `distinctProofGapFraction` on criterion risk; expose `evidenceRiskIndicator` on the scored pass. The fraction is relative to all possible criterion credit, not only supported credit. No new LLM requests or prompt changes.

## Offline comparison

Compare original indicator, distinct-proof gap fraction, cross-criterion citation reuse (fraction of a supported item's cited IDs reused by supported items outside its criterion, credit-weighted), single-citation fraction (credit-weighted) and the candidate shadow indicator. The last two raw features are diagnostics only, not incorporated in the candidate. Sharing citations or using one citation may be legitimate. Run on each frozen V2 artifact separately, never pool repeated predictions as independent documents. The source run metadata and rubric snapshot must match (exact LF/CRLF conversion permitted). The replay uses provisional reference labels only for evaluation, not feature computation. Reuse the criterion replay's tie-aware AUC and threshold curves; no production threshold is selected.

```powershell
python -m unittest discover -s SGS.Experiments/scripts -p 'test_*risk.py'
$run = 'SGS.Experiments/experiments/runs/atomic-comparison-compact-01'
python SGS.Experiments/scripts/compare_evidence_risk.py "$run/results.jsonl" "$run/run.json" SGS.Experiments/experiments/datasets/routeros-atomic-v2.json "$run/evidence-risk-study.json"
```

Adjust the results filename if it differs locally. Use an empty/new output file.

## Results on development data

Criterion-level rank AUC (severe error >=20 normalized points): full verification E2, 0.733 -> 0.825; compact E2, 0.500 -> 0.690. For >=10 points, full E2 0.672 -> 0.733 and compact E2 0.513 -> 0.618. Only 23 criteria across four documents per run, three and two severe criterion errors respectively at the 20-point threshold. The signal was motivated by the observed Lab 3 failure; these are exploratory in-sample results, not independent validation. Lab 2 and Lab 3 reset criteria are both flagged, so the signal does not itself discriminate correct from incorrect reset evidence. Compact E2 still ranks Lab 4 (0.49375, 0.5-point document error) above Lab 3 (0.45156, 12.5-point error). The document-level risk ordering is not solved. No claims of probability calibration, improved grading, or deployment readiness.

Next: offline selective-review evaluation on criterion errors with fixed review budgets and explicit ties, then independent labels/held-out cases before setting any operational threshold. Preserve teacher approval and avoid new paid grading calls for these replays.
