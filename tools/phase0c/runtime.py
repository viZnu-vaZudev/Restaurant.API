"""Bounded supervision for trusted local commands within one report-only run."""

import json
import os
import signal
import subprocess
import threading
import time
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timezone

MAX_RETRIES = 3
MAX_REPLANS = 1
MAX_TASKS = 2
MAX_SECONDS = 30 * 60


class Runtime:
    def __init__(self, journal, *, seconds=MAX_SECONDS, clock=time.monotonic):
        self.journal = journal
        self.clock = clock
        self.deadline = clock() + min(seconds, MAX_SECONDS)
        self.lock = threading.Lock()
        self.failures = Counter()
        self.retries = 0
        self.replans = 0
        self.breaker = threading.Event()

    def _record(self, event, **details):
        with self.journal.open("a", encoding="utf-8") as output:
            output.write(json.dumps({
                "event": event,
                "at": datetime.now(timezone.utc).isoformat(),
                **details,
            }, sort_keys=True) + "\n")

    def _open(self, reason):
        if not self.breaker.is_set():
            self.breaker.set()
            self._record("breaker_open", reason=reason)

    def reserve_replan(self):
        with self.lock:
            if self.breaker.is_set():
                return False
            if self.clock() >= self.deadline:
                self._open("deadline")
                return False
            if self.replans == MAX_REPLANS:
                return False
            self.replans += 1
            self._record("replan_reserved", count=self.replans)
            return True

    def failure(self, stage, reason, *, retryable):
        with self.lock:
            self.failures[stage, reason] += 1
            count = self.failures[stage, reason]
            self._record("failure", stage=stage, reason=reason, occurrences=count)
            if self.breaker.is_set():
                return False
            if self.clock() >= self.deadline:
                self._open("deadline")
            elif count >= 2:
                self._open("identical_failures")
            elif not retryable:
                self._open("non_retryable_failure")
            elif self.retries == MAX_RETRIES:
                self._open("retry_budget")
            else:
                self.retries += 1
                self._record("retry_reserved", stage=stage, count=self.retries)
                return True
            return False

    def run(self, tasks):
        with ThreadPoolExecutor(max_workers=MAX_TASKS) as pool:
            return dict(zip(tasks, pool.map(self._run_task, tasks.items())))

    def _run_task(self, task):
        name, command = task
        while True:
            with self.lock:
                if self.clock() >= self.deadline:
                    self._open("deadline")
                if self.breaker.is_set():
                    return False
                self._record("task_started", stage=name)
                try:
                    process = subprocess.Popen(command, start_new_session=True)
                except OSError:
                    process = None

            result = self._wait(process) if process is not None else "spawn_error"
            with self.lock:
                if result == "exit_0" and not self.breaker.is_set():
                    self._record("task_checkpoint", stage=name, result=result)
                    return True
            if not self.failure(name, result, retryable=result == "spawn_error"):
                return False

    def _wait(self, process):
        while True:
            remaining = self.deadline - self.clock()
            if remaining <= 0 or self.breaker.is_set():
                try:
                    os.killpg(process.pid, signal.SIGKILL)
                except ProcessLookupError:
                    pass
                process.wait()
                return "deadline" if remaining <= 0 else "circuit_open"
            try:
                return f"exit_{process.wait(timeout=min(remaining, 0.1))}"
            except subprocess.TimeoutExpired:
                continue
