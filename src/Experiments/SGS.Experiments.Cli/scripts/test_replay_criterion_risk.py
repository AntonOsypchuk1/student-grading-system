import json
import unittest

from replay_criterion_risk import replay, summarize


class RiskReplayTests(unittest.TestCase):
    def test_tied_scores_are_not_split_using_labels(self):
        rows = [{'absoluteError': 0, 'indicator': .4375},
                {'absoluteError': 75, 'indicator': .4375000000000001}]
        result = summarize(rows, 'indicator', 20)
        self.assertEqual(result['auc'], .5)
        self.assertEqual([x['reviewed'] for x in result['thresholds']], [0, 2])

    def test_no_severe_errors_has_undefined_auc(self):
        result = summarize([{'absoluteError': 1, 'indicator': .5}], 'indicator', 20)
        self.assertIsNone(result['auc'])
        self.assertIsNone(result['thresholds'][0]['severeErrorRecall'])

    def test_unscored_pairs_are_not_treated_as_zero_risk(self):
        data = {'comparable': False, 'initial': {'caseId': 'c', 'status': 'failed'},
                'verified': {'caseId': 'c', 'status': 'failed'}}
        result = replay(json.dumps(data).encode())
        self.assertEqual(len(result['skipped']), 2)
        self.assertEqual(result['phases']['verified']['documents'], [])

    def test_duplicate_pass_rejected(self):
        data = {'comparable': False, 'initial': {'caseId': 'c', 'status': 'failed'},
                'verified': {'caseId': 'c', 'status': 'failed'}}
        line = json.dumps(data).encode()
        with self.assertRaisesRegex(ValueError, 'Duplicate pass'):
            replay(line + b'\n' + line)


if __name__ == '__main__':
    unittest.main()
