# Security standards

Keep secrets in approved runtime bindings. Redact tokens, passwords, and sensitive data from logs, handoffs, memory, test artifacts, and commits. Preserve TLS verification. Use the narrowest permissions needed for tasks, services, and databases.

Enforce authorization on server-side resource access. Validate untrusted inputs at system boundaries and use structured error responses. Use SQL parameters for values and explicit allowlists for dynamic identifiers. Verify authentication, authorization, and error-path behavior when changing sensitive boundaries.
