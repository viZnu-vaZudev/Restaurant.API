"""Bounded, credential-free reads from GitHub's public REST API."""

import json
import re
import time
from urllib.error import HTTPError, URLError
from urllib.request import HTTPRedirectHandler, Request, build_opener

API = "https://api.github.com"
MAX_BYTES = 8_000_000


class Unverified(Exception):
    """Required evidence is unavailable or incomplete."""


def strict_json(raw):
    def unique(pairs):
        result = {}
        for key, value in pairs:
            if key in result:
                raise ValueError("duplicate JSON key")
            result[key] = value
        return result

    def reject_constant(value):
        raise ValueError("non-JSON number")

    return json.loads(raw, object_pairs_hook=unique, parse_constant=reject_constant)


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


class GitHub:
    def __init__(self):
        self.opener = build_opener(NoRedirect())
        self.deadline = time.monotonic() + 90
        self.remaining = 50
        self.retries = 0

    def get(self, path):
        if not path.startswith("/repos/") or not re.fullmatch(r"/[A-Za-z0-9_./?&=%-]+", path):
            raise Unverified("unexpected_api_path")
        while self.remaining and time.monotonic() < self.deadline:
            self.remaining -= 1
            try:
                request = Request(API + path, headers={
                    "Accept": "application/vnd.github+json",
                    "User-Agent": "Restaurant-Phase-0C",
                    "Cache-Control": "no-cache",
                })
                with self.opener.open(request, timeout=min(5, self.deadline - time.monotonic())) as response:
                    data = response.read(MAX_BYTES + 1)
                    if len(data) > MAX_BYTES or time.monotonic() >= self.deadline:
                        raise Unverified("api_response_budget")
                    links = response.headers.get("Link", "")
                    return strict_json(data), links
            except HTTPError as error:
                status = error.code
                error.close()
                if status not in {500, 502, 503, 504}:
                    raise Unverified(f"github_http_{status}") from None
            except (TimeoutError, URLError):
                pass
            except (ValueError, RecursionError):
                raise Unverified("invalid_api_json") from None
            if self.retries == 3:
                break
            self.retries += 1
        raise Unverified("github_request_budget_exhausted")

    def object(self, path):
        value, _ = self.get(path)
        if not isinstance(value, dict):
            raise Unverified("expected_api_object")
        return value

    def comments(self, repository, issue, expected_count):
        result = []
        for page in range(1, 6):
            values, links = self.get(f"/repos/{repository}/issues/{issue}/comments?per_page=100&page={page}")
            if not isinstance(values, list) or len(values) > 100:
                raise Unverified("invalid_comment_page")
            result.extend(values)
            if 'rel="next"' not in links:
                if len(result) != expected_count or len({row["id"] for row in result}) != len(result):
                    raise Unverified("incomplete_comment_snapshot")
                return result
        raise Unverified("comment_page_limit")
