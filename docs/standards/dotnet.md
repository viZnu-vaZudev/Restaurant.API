# ASP.NET Core and persistence standards

Use the repository-pinned .NET 10 toolchain. Keep HTTP endpoints responsible for request validation, authorization, and response mapping. Keep command and query responsibilities explicit. Treat EF Core as the write and migration path and use parameterized Dapper queries for read projections. Make transaction boundaries explicit.

Preserve API compatibility across coordinated UI and API releases. Exercise service entry points in tests, including realistic PostgreSQL behavior when persistence changes. Apply the [security](security.md) and [database](postgresql.md) standards.
