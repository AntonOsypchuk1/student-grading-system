"""Compare structural evidence-risk signals on frozen predictions without model calls."""
import argparse
import hashlib
import json
import math
from pathlib import Path

from replay_criterion_risk import replay, require, close, summarize

PENALTY = 0.25  # fixed exploratory value; not calibrated


def compare(results, run, rubric_bytes):
    # Permit only a proven LF/CRLF conversion of the exact snapshot.
    normalized = rubric_bytes.replace(b'\r\n', b'\n')
    hashes = {hashlib.sha256(x).hexdigest() for x in
              (rubric_bytes, normalized, normalized.replace(b'\n', b'\r\n'))}
    require(run['atomicRubricFileSha256'] in hashes, 'Rubric snapshot mismatch')
    rubrics = {r['assignmentId']: r for r in json.loads(rubric_bytes)}
    cases = {c['caseId']: c for c in run['cases']}
    require(set(cases) == set(rubrics), 'Case identity mismatch')
    base = replay(results)
    require(not base['skipped'], 'Study requires comparable, scored pairs')
    pairs = [json.loads(l) for l in results.splitlines() if l.strip()]
    require(len(pairs) == len(cases) and {p['initial']['caseId'] for p in pairs} == set(cases), 'Expected exactly one pair per case')
    output = {}
    for phase in ('initial', 'verified'):
        rows, docs = [], []
        for pair in pairs:
            case = pair[phase]['caseId']
            response = pair['atomicResponse']
            require(response['contextSha256'] == cases[case]['contextSha256'], 'Context snapshot mismatch')
            rubric = rubrics[case]
            require(rubric['version'] == cases[case]['rubricVersion'], 'Rubric version mismatch')
            scale = rubric['maxScore']
            total_weight = sum(c['weight'] for c in rubric['criteria'])
            cs = response[phase]['criteria']
            by_criterion = {c['id']: c for c in rubric['criteria']}
            require(set(by_criterion) == {c['id'] for c in cs}, 'Criterion IDs mismatch')
            known = {f['id'] for f in response['fragments']}
            ref_sets = {c['id']: {e for i in c['items'] if i['effectiveState']=='Supported'
                         for e in i['judgment'].get('evidenceIds', [])} for c in cs}
            original = {r['criterionId']: r for r in base['phases'][phase]['criteria'] if r['caseId']==case}
            case_rows = []
            for c in cs:
                cid = c['id']
                rc = by_criterion[cid]
                r = dict(original[cid])
                item_specs = {i['id']: i for i in rc['items']}
                require(len(c['items']) == len(item_specs) and
                        {i['judgment']['itemId'] for i in c['items']} == set(item_specs), 'Item IDs mismatch')
                other = set().union(*(s for k,s in ref_sets.items() if k!=cid))
                local, shadow, gap_fraction, reuse_fraction, thin_fraction = 0.,0.,0.,0.,0.
                for item in c['items']:
                    j = item['judgment']; spec = item_specs[j['itemId']]
                    w = spec['points']/rc['maxScore']
                    require(close(item['effectiveCredit'], scale*rc['weight']/total_weight*w), 'Effective credit mismatch')
                    u = item['uncertainty']; ids = set(j.get('evidenceIds',[]))
                    supported = item['effectiveState']=='Supported'
                    require(ids <= known and (not supported or ids), 'Invalid evidence IDs')
                    gap = supported and bool(spec.get('distinctEvidenceGroup')) and not j.get('distinctProof') and 'verification_agreement' not in item.get('factors',[])
                    local += w*u
                    shadow += w*(u + PENALTY*(1-u)*gap)
                    gap_fraction += w*gap
                    reuse_fraction += w*(len(ids & other)/len(ids) if supported else 0.)
                    thin_fraction += w*(supported and len(ids)==1)
                require(close(local,r['indicator']), 'Local baseline mismatch')
                r.update(distinctProofGapFraction=gap_fraction, crossCriterionReuse=reuse_fraction,
                         singleCitationFraction=thin_fraction, evidenceRiskIndicator=shadow,
                         evidenceRiskContribution=shadow*rc['weight']/total_weight)
                if 'risk' in c and 'evidenceRiskIndicator' in c['risk']:
                    for key in ('distinctProofGapFraction','evidenceRiskIndicator','evidenceRiskContribution'):
                        require(close(c['risk'][key],r[key]), 'Shadow risk export mismatch: '+key)
                rows.append(r);case_rows.append(r)
            d = dict(next(d for d in base['phases'][phase]['documents'] if d['caseId']==case))
            d['evidenceRiskIndicator'] = min(1.,sum(r['evidenceRiskContribution'] for r in case_rows))
            if 'evidenceRiskIndicator' in response[phase]:
                require(close(d['evidenceRiskIndicator'],response[phase]['evidenceRiskIndicator']), 'Document shadow mismatch')
            docs.append(d)
        signals = ('indicator','distinctProofGapFraction','crossCriterionReuse','singleCitationFraction','evidenceRiskIndicator')
        output[phase] = dict(criteria=rows,documents=docs,
            criterionDiagnostics={str(s):{k:summarize(rows,k,s) for k in signals} for s in (10,20)},
            documentDiagnostics={str(s):{k:summarize(docs,k,s) for k in ('indicator','evidenceRiskIndicator')} for s in (10,20)})
    return dict(schema='evidence-risk-study-v1', sourceSha256=hashlib.sha256(results).hexdigest(),
                rubricSha256=run['atomicRubricFileSha256'], penalty=PENALTY, phases=output,
                scope='Exploratory shadow diagnostics on provisional development data; no threshold selected')


def main():
    p=argparse.ArgumentParser(description=__doc__)
    for name in ('results','run','rubric','output'): p.add_argument(name,type=Path)
    a=p.parse_args()
    report=compare(a.results.read_bytes(),json.loads(a.run.read_text(encoding='utf-8-sig')),a.rubric.read_bytes())
    a.output.parent.mkdir(parents=True,exist_ok=True)
    with a.output.open('x',encoding='utf-8') as f:
        json.dump(report,f,indent=2,allow_nan=False);f.write('\n')


if __name__=='__main__':main()
