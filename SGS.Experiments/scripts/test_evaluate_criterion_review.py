import unittest
from evaluate_criterion_review import recommend, evaluate


def row(id, risk=.5, contribution=.05, unresolved=0, critical=False, error=0, case='a'):
    return dict(caseId=case, criterionId=id, indicator=risk, contribution=contribution,
        evidenceRiskIndicator=risk, evidenceRiskContribution=contribution, effectiveCredit=10,
        unresolvedCredit=unresolved, hasCriticalConflict=critical, absoluteError=error,
        referenceKind='provisional')


class CriterionReviewTests(unittest.TestCase):
    def test_mandatory_overflow(self):
        rows = [row('a', .9), row('b', .3, unresolved=1), row('c', .2, critical=True)]
        self.assertEqual([x['criterionId'] for x in recommend(rows, 1, 'evidence')], ['c', 'b'])
        config = next(x for x in evaluate(rows)['configurations'] if x['requestedFraction']==0 and x['strategy']=='evidence')
        self.assertEqual(config['reviewedCount'], 2)
        self.assertTrue(config['plans'][0]['budgetExceeded'])

    def test_ties_and_contribution(self):
        rows = [row('c', .5, .02), row('d', .4, .1), row('b', .5, .03), row('a', .5000000000000001, .03)]
        self.assertEqual([x['criterionId'] for x in recommend(rows, 2, 'evidence')], ['a', 'b'])
        self.assertEqual([x['criterionId'] for x in recommend(rows[::-1], 2, 'evidence')], ['a', 'b'])

    def test_budget_is_per_document_and_labels_do_not_select(self):
        rows = [row('a', .9, error=0), row('b', .1, error=75), row('a', .9, case='b'), row('b', .1, case='b', error=None)]
        config = next(x for x in evaluate(rows)['configurations'] if x['requestedFraction']==.25 and x['strategy']=='evidence')
        self.assertEqual(config['reviewedCount'], 2)
        self.assertEqual(config['severeErrors']['20']['captured'], 0)
        self.assertEqual(config['labeledRemaining'], 1)
        self.assertEqual(config['residualMae'], 75)
        self.assertEqual(config['severeErrors']['20']['recall'], 0)

    def test_invalid_rows(self):
        with self.assertRaises(ValueError): evaluate([row('a'), row('a')])
        with self.assertRaises(ValueError): evaluate([row('a', risk=float('nan'))])


if __name__ == '__main__':
    unittest.main()
