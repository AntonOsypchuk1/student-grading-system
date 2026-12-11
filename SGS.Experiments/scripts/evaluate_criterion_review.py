"""Replay advisory criterion review budgets on evidence-risk-study-v1 reports."""
import argparse
import hashlib
import json
import math
from collections import defaultdict
from pathlib import Path

SIGNALS = {
    'original': ('indicator', 'contribution'),
    'evidence': ('evidenceRiskIndicator', 'evidenceRiskContribution'),
    'document_impact': ('evidenceRiskContribution', 'evidenceRiskIndicator'),
}
RATES = (0, .25, .5, .75, 1)


def mandatory(row):
    return row['hasCriticalConflict'] or row['unresolvedCredit'] > 0


def recommend(rows, budget, strategy):
    primary, secondary = SIGNALS[strategy]
    ordered = sorted(rows, key=lambda r: (not mandatory(r), not r['hasCriticalConflict'],
        -round(r[primary], 10), -round(r[secondary], 10), r['criterionId']))
    count = max(min(budget, len(rows)), sum(mandatory(r) for r in rows))
    return ordered[:count]


def evaluate(rows):
    groups = defaultdict(list)
    seen = set()
    for r in rows:
        key = (r['caseId'], r['criterionId'])
        if key in seen or any(not isinstance(v, str) or not v.strip() for v in key):
            raise ValueError('Duplicate or invalid criterion identity')
        seen.add(key)
        for field in {f for fields in SIGNALS.values() for f in fields}:
            v = r[field]
            if type(v) not in (int, float) or not math.isfinite(v) or not 0 <= v <= 1 + 1e-8:
                raise ValueError(f'Invalid risk: {field}')
        if type(r['hasCriticalConflict']) is not bool:
            raise ValueError('Invalid critical conflict flag')
        for field in ('effectiveCredit', 'unresolvedCredit'):
            v = r[field]
            if type(v) not in (int, float) or not math.isfinite(v) or v < 0:
                raise ValueError(f'Invalid credit: {field}')
        if r['effectiveCredit'] <= 0 or r['unresolvedCredit'] > r['effectiveCredit'] + 1e-8:
            raise ValueError('Invalid credit totals')
        v = r['absoluteError']
        if v is not None and (type(v) not in (int, float) or not math.isfinite(v) or not 0 <= v <= 100 + 1e-8):
            raise ValueError('Invalid reference error')
        groups[key[0]].append(r)
    if not rows:
        raise ValueError('Empty phase')
    labeled = [r for r in rows if r['absoluteError'] is not None]
    total_error = sum(r['absoluteError'] for r in labeled)
    result = []
    for rate in RATES:
        for strategy in SIGNALS:
            selected = []
            plans = []
            for case, items in sorted(groups.items()):
                budget = math.ceil(rate * len(items))
                chosen = recommend(items, budget, strategy)
                selected.extend(chosen)
                plans.append(dict(caseId=case, requestedBudget=budget, recommendedCount=len(chosen),
                    mandatoryCount=sum(mandatory(r) for r in items), budgetExceeded=len(chosen)>budget,
                    selectedCriterionIds=[r['criterionId'] for r in chosen]))
            keys = {(r['caseId'], r['criterionId']) for r in selected}
            reviewed = [r for r in labeled if (r['caseId'], r['criterionId']) in keys]
            remaining = [r for r in labeled if (r['caseId'], r['criterionId']) not in keys]
            captured = sum(r['absoluteError'] for r in reviewed)
            errors = {}
            for severity in (10,20):
                n = sum(r['absoluteError'] + 1e-8 >= severity for r in labeled)
                k = sum(r['absoluteError'] + 1e-8 >= severity for r in reviewed)
                errors[str(severity)] = dict(total=n, captured=k, recall=k/n if n else None)
            result.append(dict(strategy=strategy, requestedFraction=rate,
                requestedCount=sum(p['requestedBudget'] for p in plans), reviewedCount=len(selected),
                reviewRate=len(selected)/len(rows), labeledReviewed=len(reviewed), labeledRemaining=len(remaining),
                residualMae=sum(r['absoluteError'] for r in remaining)/len(remaining) if remaining else None,
                errorMassCaptured=captured/total_error if total_error else None, severeErrors=errors, plans=plans))
    return dict(criteria=len(rows), documents=len(groups), labeled=len(labeled),
        referenceKinds=sorted({r['referenceKind'] for r in labeled}), configurations=result)


def replay(data):
    report = json.loads(data)
    if report['schema'] != 'evidence-risk-study-v1' or report['penalty'] != .25:
        raise ValueError('Unexpected input study version or coefficient')
    return dict(schema='criterion-review-study-v1', inputSha256=hashlib.sha256(data).hexdigest(),
        sourceSha256=report['sourceSha256'], rubricSha256=report['rubricSha256'],
        scope='Advisory ranking replay on development data; not automatic acceptance or independent validation',
        phases={p: evaluate(report['phases'][p]['criteria']) for p in ('initial','verified')})


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('study', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    report = replay(args.study.read_bytes())
    args.output.parent.mkdir(parents=True, exist_ok=True)
    with args.output.open('x', encoding='utf-8') as f:
        json.dump(report, f, indent=2, allow_nan=False)
        f.write('\n')


if __name__ == '__main__':
    main()
