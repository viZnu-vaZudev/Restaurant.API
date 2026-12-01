# PostgreSQL standards

Use explicit constraints for data invariants and review queries and indexes against expected access patterns. Bind values as parameters and review locking, transaction duration, and concurrent behavior.

Review migrations against representative existing data. Document compatibility during rollout and the rollback or restore path before destructive changes. Verify affected migrations and queries in development using appropriately scoped credentials. Redact credentials and production data from evidence.
