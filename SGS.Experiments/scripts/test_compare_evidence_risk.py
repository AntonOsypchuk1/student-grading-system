import hashlib
import json
import unittest

from compare_evidence_risk import compare


class EvidenceRiskReplayTests(unittest.TestCase):
    def fixture(self):
        rubric = [dict(assignmentId='c', version='v1', maxScore=100, criteria=[dict(
            id='criterion', maxScore=10, weight=1, items=[dict(id='a', points=5, distinctEvidenceGroup='g'),
                                                          dict(id='b', points=5, distinctEvidenceGroup='g')])])]
        data = json.dumps(rubric).encode()
        run = dict(atomicRubricFileSha256=hashlib.sha256(data).hexdigest(),
                   cases=[dict(caseId='c', rubricVersion='v1', contextSha256='context')])
        items = [dict(judgment=dict(itemId=i, evidenceIds=[f]), effectiveState='Supported', effectiveCredit=50,
                      uncertainty=.25, factors=['unverified_judgment']) for i, f in [('a','E0001'),('b','E0002')]]
        response = dict(maxScore=100, candidateScore=100, riskIndicator=.25,
                        criteria=[dict(id='criterion', maxScore=10, confirmedPoints=10, items=items)])
        attempt = dict(caseId='c', status='scored', maxScore=100, score=100, referenceScore=50, riskIndicator=.25,
                       referenceKind='provisional', criterionComparisons=[dict(criterionId='criterion',maxScore=10,score=10,referenceScore=5)])
        pair = dict(comparable=True, initial=attempt, verified=attempt, atomicResponse=dict(
            contextSha256='context', fragments=[dict(id='E0001'),dict(id='E0002')], initial=response,verified=response))
        return pair,run,data

    def test_shadow_preserves_baseline(self):
        pair,run,data=self.fixture()
        r=compare(json.dumps(pair).encode(),run,data)['phases']['verified']['criteria'][0]
        self.assertAlmostEqual(r['indicator'],.25)
        self.assertAlmostEqual(r['evidenceRiskIndicator'],.4375)
        self.assertEqual(r['distinctProofGapFraction'],1)
        self.assertEqual(r['crossCriterionReuse'],0)
        self.assertEqual(r['singleCitationFraction'],1)

    def test_full_agreement_and_distinct_proof_do_not_incur_penalty(self):
        pair,run,data=self.fixture()
        items=pair['atomicResponse']['verified']['criteria'][0]['items']
        items[0]['factors']=['verification_agreement']
        items[1]['judgment']['distinctProof']={'evidenceId':'E0002','text':'event'}
        r=compare(json.dumps(pair).encode(),run,data)['phases']['verified']['criteria'][0]
        self.assertAlmostEqual(r['evidenceRiskIndicator'],.25)
        self.assertEqual(r['distinctProofGapFraction'],0)

    def test_snapshot_mismatch_rejected(self):
        pair,run,data=self.fixture()
        run['atomicRubricFileSha256']='different'
        with self.assertRaisesRegex(ValueError,'Rubric snapshot mismatch'):
            compare(json.dumps(pair).encode(),run,data)

    def test_unknown_citation_rejected(self):
        pair,run,data=self.fixture()
        pair['atomicResponse']['verified']['criteria'][0]['items'][0]['judgment']['evidenceIds']=['unknown']
        with self.assertRaisesRegex(ValueError,'Invalid evidence IDs'):
            compare(json.dumps(pair).encode(),run,data)


if __name__=='__main__':unittest.main()
