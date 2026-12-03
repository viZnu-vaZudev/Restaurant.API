"""Check the unauthenticated Foundation contract against a running HTTPS API."""

import argparse
import http.client
import json
import ssl
import unittest
from urllib.parse import parse_qs, urlsplit


class FoundationContractTests(unittest.TestCase):
    def request(self, method, path, body=None, headers=None):
        connection = http.client.HTTPSConnection(
            endpoint.hostname, endpoint.port, context=tls, timeout=10
        )
        try:
            connection.request(method, path, body, headers or {})
            response = connection.getresponse()
            return response.status, response.headers, response.read()
        finally:
            connection.close()

    def test_foundation_status(self):
        status, headers, body = self.request("GET", "/api/v1/foundation/status")
        self.assertEqual(status, 200)
        self.assertEqual(headers.get_content_type(), "application/json")
        self.assertEqual(json.loads(body), {"status": "ready", "apiVersion": "v1"})

    def test_anonymous_session(self):
        status, headers, body = self.request("GET", "/api/v1/session")
        self.assertEqual(status, 200)
        self.assertEqual(headers.get_content_type(), "application/json")
        self.assertIn("no-store", headers.get("Cache-Control", ""))
        self.assertEqual(json.loads(body), {"authenticated": False, "displayName": None})

    def test_portal_and_admin_access_require_login(self):
        for app in ("portal", "globalAdmin"):
            with self.subTest(app=app):
                status, headers, body = self.request(
                    "GET", f"/api/v1/session/access?app={app}"
                )
                self.assertEqual(status, 401)
                self.assertEqual(headers.get_content_type(), "application/problem+json")
                self.assertEqual(json.loads(body)["status"], 401)

    def test_logout_requires_antiforgery_token(self):
        status, headers, body = self.request("POST", "/api/v1/session/logout", "")
        self.assertEqual(status, 400)
        self.assertEqual(headers.get_content_type(), "application/problem+json")
        self.assertEqual(json.loads(body)["status"], 400)

    def test_login_challenges_with_code_and_pkce(self):
        status, headers, _ = self.request("GET", "/api/v1/session/login?app=portal")
        self.assertEqual(status, 302)
        redirect = urlsplit(headers["Location"])
        self.assertEqual((redirect.scheme, redirect.netloc), (endpoint.scheme, endpoint.netloc))
        self.assertEqual(redirect.path, "/connect/authorize")
        query = parse_qs(redirect.query)
        self.assertEqual(query["response_type"], ["code"])
        self.assertEqual(query["code_challenge_method"], ["S256"])
        self.assertTrue(query["code_challenge"][0])
        self.assertTrue(query["state"][0])
        self.assertEqual(query["redirect_uri"], [f"{endpoint.scheme}://{endpoint.netloc}/signin-oidc"])

    def test_invalid_application_returns_correlated_problem(self):
        status, headers, body = self.request("GET", "/api/v1/session/login?app=unknown")
        self.assertEqual(status, 400)
        self.assertEqual(headers.get_content_type(), "application/problem+json")
        self.assertTrue(headers["X-Correlation-ID"])
        self.assertEqual(json.loads(body)["correlationId"], headers["X-Correlation-ID"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("origin", help="HTTPS origin of the Foundation API")
    parser.add_argument("--ca", help="PEM file for the local TLS trust anchor")
    arguments = parser.parse_args()
    endpoint = urlsplit(arguments.origin)
    if endpoint.scheme != "https" or not endpoint.hostname or endpoint.path not in ("", "/"):
        parser.error("origin must be an HTTPS origin")
    tls = ssl.create_default_context(cafile=arguments.ca)
    unittest.main(argv=[__file__], verbosity=2)
