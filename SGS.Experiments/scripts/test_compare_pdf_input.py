import argparse
import base64
import io
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from pypdf import PdfWriter

import compare_pdf_input as comparison


class PdfComparisonTests(unittest.TestCase):
    def setUp(self):
        writer = PdfWriter()
        writer.add_blank_page(width=100, height=100)
        pdf = io.BytesIO()
        writer.write(pdf)
        self.pdf = pdf.getvalue()
        self.case = {"id": "fixture", "question": "Explain configuration", "maxScore": 100,
                     "submissionFile": "submission.pdf", "criteria": [
                         {"id": "a", "description": "First", "maxScore": 10, "weight": 1},
                         {"id": "b", "description": "Second", "maxScore": 20, "weight": 3}],
                     "reference": {"kind": "provisional", "score": 50, "note": "PRIVATE_LABEL",
                                   "criteria": [{"criterionId": "a", "score": 5, "pages": [1]},
                                                {"criterionId": "b", "score": 10, "pages": [1]}]}}
        self.sub = {"caseId": "fixture", "sourceSha256": comparison.sha(self.pdf), "status": "partial",
                    "text": "🧪 Test", "blocks": [{"sourceId": "s", "startOffset": 1, "length": 7, "text": "🧪 Test"}],
                    "sources": [{"sourceId": "s", "pageNumber": 1, "text": "X🧪 Test"}]}
        self.rows = [{"id": "a", "score": 5, "explanation": "Supported", "evidence": [{"page": 1, "observation": "Test"}]},
                     {"id": "b", "score": 10, "explanation": "Supported", "evidence": [{"page": 1, "observation": "Test"}]}]
        self.args = argparse.Namespace(max_tokens=4096, timeout=180)

    def test_preflight_validates_hash_and_utf16_spans(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root/"submission.pdf").write_bytes(self.pdf)
            prepared = root/"prepared.json"
            prepared.write_text(json.dumps({"dataset": {"cases": [self.case]}, "submissions": [self.sub]}), encoding="utf-8")
            _, _, cases = comparison.load_cases(prepared, root)
            self.assertEqual(cases[0][3], 1)
            self.assertEqual(cases[0][4], "[PDF page 1]\n\n🧪 Test")
            (root/"submission.pdf").write_bytes(self.pdf + b"tampered")
            with self.assertRaisesRegex(ValueError, "hash mismatch"):
                comparison.load_cases(prepared, root)

    def test_only_document_input_differs_and_labels_are_not_sent(self):
        a, b = [comparison.build_request(self.case, self.pdf, 1, "[PDF page 1]\n\nTest", mode, 4096) for mode in comparison.MODES]
        self.assertEqual(a["messages"][0], b["messages"][0])
        self.assertEqual(a["messages"][1]["content"][0], b["messages"][1]["content"][0])
        self.assertEqual(a["model"], b["model"])
        self.assertEqual(a["provider"], b["provider"])
        self.assertEqual(a["max_tokens"], b["max_tokens"])
        self.assertNotIn("PRIVATE_LABEL", json.dumps(a)+json.dumps(b))
        self.assertNotIn("reference", json.dumps(a["messages"][1]["content"][0]))
        self.assertEqual(b["plugins"], [{"id": "file-parser", "pdf": {"engine": "native"}}])
        data = b["messages"][1]["content"][1]["file"]["file_data"]
        self.assertEqual(base64.b64decode(data.split(",", 1)[1]), self.pdf)
        self.assertNotIn("plugins", a)

    def test_weighted_score_and_citation_failure_are_separate(self):
        self.rows[0]["score"] = 10
        self.rows[1]["evidence"][0]["page"] = 9
        score, tasks = comparison.grade(self.case, 1, json.dumps({"criteria": self.rows}))
        self.assertEqual(score, 62.5)
        self.assertEqual(tasks[1]["issues"], ["invalid_page"])
        self.assertEqual(tasks[1]["validPageReferences"], 0)

    def test_invalid_criterion_set_or_score_is_rejected(self):
        with self.assertRaises(ValueError):
            comparison.grade(self.case, 1, json.dumps({"criteria": [self.rows[0], self.rows[0]]}))
        self.rows[0]["score"] = 11
        with self.assertRaises(ValueError):
            comparison.grade(self.case, 1, json.dumps({"criteria": self.rows}))

    def fake_response(self, finish="stop"):
        return 200, {"model": comparison.MODEL, "provider": "OpenAI", "id": "fake",
                     "usage": {"prompt_tokens": 100, "completion_tokens": 50, "cost": 0.001},
                     "choices": [{"finish_reason": finish, "message": {"content": json.dumps({"criteria": self.rows})}}]}

    def test_paired_metrics_and_transport_mismatch(self):
        with patch.object(comparison, "call_api", return_value=self.fake_response()) as call:
            attempts = [comparison.evaluate(self.case, self.sub, self.pdf, 1, "Test", mode, 1, self.args, "fake") for mode in comparison.MODES]
        self.assertEqual(call.call_count, 2)
        result = comparison.summarize(attempts)
        self.assertEqual(result["pairedScoredAndLabeled"], 1)
        self.assertEqual(result["pairedSgsMaePp"], 0)
        self.assertEqual(result["pairedLabeledCriteria"], 2)
        attempts[1]["model"] += "-different-version"
        self.assertEqual(comparison.summarize(attempts)["pairedScoredAndLabeled"], 0)

    def test_output_limit_no_retry_and_no_score(self):
        with patch.object(comparison, "call_api", return_value=self.fake_response("length")) as call:
            result = comparison.evaluate(self.case, self.sub, self.pdf, 1, "Test", comparison.MODES[0], 1, self.args, "fake")
        self.assertEqual(call.call_count, 1)
        self.assertEqual(result["failure"], "output_limit")
        self.assertIsNone(result["score"])


if __name__ == "__main__":
    unittest.main()
