# Restaurant Management project context

| Repository | Responsibility |
| --- | --- |
| [Restaurant.API](https://github.com/viZnu-vaZudev/Restaurant.API) | ASP.NET Core 10 service, CQRS, EF Core writes and migrations, Dapper read projections, PostgreSQL, and canonical project documentation. |
| [Restaurant.UI](https://github.com/viZnu-vaZudev/Restaurant.UI) | Angular 22 frontend, interaction behavior, accessibility, and API consumption. |

The product owner approves requirements through the Business Analyst. The Orchestrator coordinates the two repositories and records the applicable requirement version and base commit for each assignment. A cross-repository change must identify the API contract revision, its consumers, and the landing order.

Use the published RestaurantManagement cloud environment and the existing checkouts. Read the [workflow](workflow.md) for approval and verification, and [project memory](memory.md) for established decisions. Business records live in [the requirements index](../business/requirements/README.md). Product terminology and business behavior enter this record only after confirmation.
