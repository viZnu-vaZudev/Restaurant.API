"""Run the fixed synthetic suite and emit redacted, digestible evidence."""

import hashlib
import json
import os
import sys
from pathlib import Path

from fixtures import scenarios
from guards import evaluate
from runtime import Runtime


def main(directory):
    directory.mkdir(parents=True, exist_ok=False)
    records = []
    for name, case, reservations, guard, expected in scenarios():
        result = evaluate(case, reservations)
        actual = result.get(guard) if guard == "execution" else result["checks"][guard]
        records.append({"scenario": name, "expected": expected, "actual": actual, **result})
    runtime = Runtime(directory / "checkpoints.jsonl")
    tests = runtime.run({
        "unit_tests": (
            sys.executable, "-B", "-m", "unittest", "discover",
            "-s", str(Path(__file__).resolve().parent), "-v",
        ),
    })
    passed = all(tests.values()) and all(row["expected"] == row["actual"] for row in records)
    report = {
        "mode": "report-only",
        "evidence": "synthetic",
        "revision": os.environ.get("GITHUB_SHA"),
        "run_id": os.environ.get("GITHUB_RUN_ID"),
        "run_attempt": os.environ.get("GITHUB_RUN_ATTEMPT"),
        "tests": tests,
        "passed": passed,
        "scenarios": records,
    }
    (directory / "report.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    with (directory / "SHA256SUMS").open("w", encoding="utf-8") as manifest:
        for filename in ("report.json", "checkpoints.jsonl"):
            digest = hashlib.sha256((directory / filename).read_bytes()).hexdigest()
            manifest.write(f"{digest}  {filename}\n")
    print(f"Report-only rehearsal: {len(records)} scenarios, passed={passed}")
    return 0 if passed else 1


if __name__ == "__main__":
    sys.exit(main(Path(sys.argv[1])))
