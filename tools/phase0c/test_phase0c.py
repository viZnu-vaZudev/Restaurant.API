import json
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

from fixtures import scenarios, valid
from guards import ALLOW, BLOCK, UNVERIFIED, evaluate
from runtime import Runtime


class GuardTests(unittest.TestCase):
    def test_scenario_matrix(self):
        for name, case, reservations, guard, expected in scenarios():
            with self.subTest(name=name):
                result = evaluate(case, reservations)
                if guard == "execution":
                    self.assertEqual(result["execution"], ALLOW)
                    self.assertEqual(result["publication"], ALLOW)
                else:
                    self.assertEqual(result["checks"][guard], expected)
                    self.assertEqual(result["publication"], expected)
                    self.assertEqual(result["execution"], ALLOW if guard == "publication_authorization" else expected)

    def test_duplicate_reservation_survives_second_admission(self):
        reservations = set()
        self.assertEqual(evaluate(valid(), reservations)["execution"], ALLOW)
        self.assertEqual(evaluate(valid(), reservations)["checks"]["duplicate"], BLOCK)

    def test_missing_dependency_evidence(self):
        case = valid()
        case["dependency_evidence"] = {}
        self.assertEqual(evaluate(case, set())["execution"], UNVERIFIED)

    def test_disallowed_routes_and_file_changes(self):
        for replacement in [
            {"operation": "rename", "source": "outside.txt", "path": "fixtures/example.txt", "mode": "100644"},
            {"operation": "modify", "path": "fixtures/example.txt", "mode": "120000"},
            {"operation": "modify", "path": "fixtures/example.txt", "mode": "160000"},
        ]:
            with self.subTest(replacement=replacement):
                case = valid()
                case["changes"] = [replacement]
                self.assertEqual(evaluate(case, set())["execution"], BLOCK)
        case = valid()
        case["route"]["head"] = "main"
        self.assertEqual(evaluate(case, set())["execution"], BLOCK)


class RuntimeTests(unittest.TestCase):
    def setUp(self):
        directory = self.enterContext(tempfile.TemporaryDirectory())
        self.journal = Path(directory) / "audit.jsonl"
        self.runtime = Runtime(self.journal)

    def events(self):
        return [json.loads(row) for row in self.journal.read_text().splitlines()]

    def test_three_retries_and_breaker(self):
        for stage in ("one", "two", "three"):
            self.assertTrue(self.runtime.failure(stage, "synthetic", retryable=True))
        self.assertFalse(self.runtime.failure("four", "synthetic", retryable=True))
        self.assertTrue(self.runtime.breaker.is_set())
        self.assertEqual(self.events()[-1]["reason"], "retry_budget")

    def test_second_identical_failure_stops(self):
        self.assertTrue(self.runtime.failure("stage", "spawn_error", retryable=True))
        self.assertFalse(self.runtime.failure("stage", "spawn_error", retryable=True))
        self.assertEqual(self.events()[-1]["reason"], "identical_failures")
        self.assertEqual(self.runtime.run({"blocked": (sys.executable, "-c", "pass")}), {"blocked": False})

    def test_one_replan(self):
        self.assertTrue(self.runtime.reserve_replan())
        self.assertFalse(self.runtime.reserve_replan())

    def test_deadline_terminates_owned_process(self):
        self.runtime = Runtime(self.journal, seconds=0.2)
        result = self.runtime.run({"slow": (sys.executable, "-c", "import time; time.sleep(10)")})
        self.assertEqual(result, {"slow": False})
        self.assertEqual(self.events()[-1]["reason"], "deadline")

    def test_at_most_two_concurrent_tasks(self):
        tasks = {str(i): (sys.executable, "-c", "import time; time.sleep(0.1)") for i in range(4)}
        self.assertTrue(all(self.runtime.run(tasks).values()))
        active = peak = 0
        for event in self.events():
            if event["event"] == "task_started":
                active += 1
                peak = max(peak, active)
            if event["event"] == "task_checkpoint":
                active -= 1
        self.assertEqual((active, peak), (0, 2))

    def test_failed_spawn_is_retried_once_then_stops(self):
        with patch("runtime.subprocess.Popen", side_effect=OSError):
            self.assertEqual(self.runtime.run({"unavailable": ("unused",)}), {"unavailable": False})
        self.assertEqual([event["event"] for event in self.events()].count("retry_reserved"), 1)

    def test_non_retryable_failure_opens_breaker_without_retry(self):
        self.assertEqual(self.runtime.run({"failed": (sys.executable, "-c", "raise SystemExit(7)")}), {"failed": False})
        self.assertEqual(self.events()[-1]["reason"], "non_retryable_failure")
        self.assertEqual(self.runtime.retries, 0)
