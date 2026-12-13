"""Offline diagnostic of existing atomic risk signals; no model requests or fitting."""
import argparse
import hashlib
import json
import math
from pathlib import Path


def require(condition, message):
    if not condition:
        raise ValueError(message)


def number(value, low, high):
    require(type(value) in (int, float) and math.isfinite(value) and low <= value <= high,
            f"Invalid numeric value: {value!r}")
    return value


def close(a, b):
    return math.isclose(a, b, rel_tol=1e-8, abs_tol=1e-8)


def summarize(rows, signal, severity):
    # Thresholds are descriptive only. Group ties, never use labels to break ties.
    rows = [r for r in rows if r['absoluteError'] is not None]
    severe = [r for r in rows if r['absoluteError'] + 1e-8 >= severity]
    points = []
    for threshold in [None] + sorted({round(r[signal], 10) for r in rows}, reverse=True):
        review = [r for r in rows if threshold is not None and round(r[signal], 10) >= threshold]
        auto = [r for r in rows if r not in review]
        caught = sum(r['absoluteError'] + 1e-8 >= severity for r in review)
        points.append(dict(threshold=threshold, reviewed=len(review), reviewRate=len(review)/len(rows) if rows else None,
                           severeErrorsCaptured=caught, severeErrorRecall=caught/len(severe) if severe else None,
                           remainingMae=sum(r['absoluteError'] for r in auto)/len(auto) if auto else None))
    nonsevere = [r for r in rows if r['absoluteError'] + 1e-8 < severity]
    # Pairwise rank AUC with ties receiving half credit; null when undefined.
    auc = (sum((1 if round(a[signal],10)>round(b[signal],10) else
                .5 if round(a[signal],10)==round(b[signal],10) else 0)
               for a in severe for b in nonsevere)/(len(severe)*len(nonsevere))
           if severe and nonsevere else None)
    return dict(labeled=len(rows), severeErrors=len(severe), auc=auc, thresholds=points)


def replay(data):
    passes = {'initial': {'documents': [], 'criteria': []}, 'verified': {'documents': [], 'criteria': []}}
    skipped = []
    seen = set()
    for line in data.splitlines():
        if not line.strip():
            continue
        pair = json.loads(line)
        for name, out in passes.items():
            attempt = pair[name]
            case = attempt['caseId']
            identity = (name, case, attempt.get('repetition', 1))
            require(identity not in seen, f"Duplicate pass: {identity}")
            seen.add(identity)
            response = (pair.get('atomicResponse') or {}).get(name)
            if not pair.get('comparable') or attempt['status'] != 'scored' or not response:
                skipped.append(dict(caseId=case, phase=name, reason='noncomparable_or_unscored'))
                continue
            scale = number(attempt['maxScore'], 1e-15, math.inf)
            require(close(response['maxScore'], scale) and close(response['candidateScore'], attempt['score']), 'Score/scale mismatch')
            comps = attempt['criterionComparisons']
            by_id = {c['criterionId']: c for c in comps}
            require(len(comps) == len(by_id) and set(by_id) == {c['id'] for c in response['criteria']}, 'Criterion identity mismatch')
            rows = []
            ids = set()
            for c in response['criteria']:
                items = c['items']
                require(items, 'Empty criterion')
                credits = [number(i['effectiveCredit'], 0, scale+1e-8) for i in items]
                u = [number(i['uncertainty'], 0, 1) for i in items]
                for item in items:
                    item_id = item['judgment']['itemId']
                    require(item_id not in ids, 'Duplicate item')
                    ids.add(item_id)
                total = sum(credits)
                require(total > 0, 'Criterion has no effective credit')
                local = sum((w/total)*v for w,v in zip(credits,u))
                contribution = sum((w/scale)*v for w,v in zip(credits,u))
                cmp = by_id[c['id']]
                cmax = number(c['maxScore'], 1e-15, math.inf)
                score = number(cmp['score'], 0, cmax+1e-8)
                require(close(cmp['maxScore'], cmax) and close(c.get('confirmedPoints',0), score), 'Criterion score mismatch')
                reference = cmp.get('referenceScore')
                error = None if reference is None else 100*abs(score-number(reference,0,cmax))/cmax
                row = dict(caseId=case, criterionId=c['id'], referenceKind=attempt['referenceKind'],
                           score=score, referenceScore=reference, maxScore=cmax, absoluteError=error,
                           indicator=local, contribution=contribution, maximumItemUncertainty=max(u), effectiveCredit=total,
                           unresolvedCredit=sum(w for w,i in zip(credits,items) if i['effectiveState']=='InsufficientEvidence'),
                           hasCriticalConflict=any(v==1 and 'critical_requirement' in i.get('factors',[]) for v,i in zip(u,items)))
                if 'risk' in c:
                    risk = c['risk']
                    for k in ('indicator','contribution','maximumItemUncertainty','effectiveCredit','unresolvedCredit'):
                        require(close(risk.get(k,0),row[k]), f'Exported risk mismatch: {k}')
                    require(risk.get('hasCriticalConflict',False)==row['hasCriticalConflict'],'Critical conflict mismatch')
                rows.append(row)
            require(close(sum(r['effectiveCredit'] for r in rows),scale), 'Credit does not sum to scale')
            indicator=number(response.get('riskIndicator',0),0,1)
            require(close(min(1,sum(r['contribution'] for r in rows)),indicator) and close(indicator,attempt['riskIndicator']), 'Document risk mismatch')
            ref = attempt.get('referenceScore')
            error = None if ref is None else 100*abs(attempt['score']-number(ref,0,scale))/scale
            out['documents'].append(dict(caseId=case, referenceKind=attempt['referenceKind'], score=attempt['score'],
                referenceScore=ref, absoluteError=error, indicator=indicator,
                maximumCriterionRisk=max(r['indicator'] for r in rows), maximumItemUncertainty=max(r['maximumItemUncertainty'] for r in rows)))
            out['criteria'].extend(rows)
    for out in passes.values():
        out['diagnostics'] = {}
        for level, signals in [('documents', ('indicator','maximumCriterionRisk','maximumItemUncertainty')),
                               ('criteria', ('indicator','maximumItemUncertainty','contribution'))]:
            out['diagnostics'][level] = {str(severity): {signal: summarize(out[level],signal,severity)
                for signal in signals} for severity in (10,20)}
    return dict(schema='criterion-risk-replay-v1', sourceSha256=hashlib.sha256(data).hexdigest(),
                scope='descriptive replay, not calibration or a deployed review policy', skipped=skipped, phases=passes)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('results',type=Path)
    parser.add_argument('output',type=Path)
    args = parser.parse_args()
    report = replay(args.results.read_bytes())
    args.output.parent.mkdir(parents=True,exist_ok=True)
    with args.output.open('x',encoding='utf-8') as f:
        json.dump(report,f,ensure_ascii=False,indent=2,allow_nan=False)
        f.write('\n')


if __name__ == '__main__':
    main()
