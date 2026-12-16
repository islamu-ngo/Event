---
description: Understand layer ownership, CQRS request flow, repository boundaries, and HAL response assembly.
---

# Clean Architecture Conventions

ISLAMU Event strictly enforces Clean Architecture. Business domain rules are completely isolated from web frameworks, persistence mechanisms, and third-party SDKs. Dependencies point inward:

```
API / Composition ──> Persistence / Infrastructure ──> Application ──> Domain
```

*(Note: The arrows describe compile-time project dependencies, not runtime request execution flow).*

## Application authority, EF-first storage

The C# backend owns authorization, business rules, workflows, concurrency
coordination and completion. "API-owned" does not mean putting those rules in
controllers: Application coordinates the use case, Domain owns its rules, and
Persistence implements storage with EF Core/LINQ and supported provider libraries.
The database supplies transactions, foreign keys, uniqueness, constraints and
useful tenant isolation—not a second business application built from stored
procedures or privileged routines.

Use LINQ to filter and project data. Prefer tracked changes and `SaveChangesAsync`
for a unit of work, or use conditional EF Core updates and deletes with an
affected-row check. Keep authorization, concurrency checks, revision updates
and rollback in the C# workflow. Let EF Core generate the SQL.

If PostgreSQL returns `42501`, first check the login, grants and tenant
policies. A narrower purpose-specific grant or a restricted view mapped in EF
Core may allow the original query to run safely. Verify the intended operation
and direct-access denials under the deployed roles. Do not copy an existing
privileged routine to work around missing permissions.

For a capability EF Core cannot express, check the supported provider API
before adding handwritten SQL. Document the remaining gap and test the
smallest necessary infrastructure operation, such as installing an RLS policy
or inspecting PostgreSQL privileges. Some older persistence paths still use
native routines while the transition is underway. See
[the architecture and storage boundary](../getting-started/architecture-and-request-flows.md#application-authority-and-database-storage).

---

## Layer Responsibilities

### 1. Domain (`Explore.Domain`)
The core of the system. Owns aggregates, entities, value objects, domain invariants, state machines, and domain events.
* **Strict Rule**: Zero dependencies on EF Core, ASP.NET Core, HTTP, or third-party libraries.

### 2. Application (`Explore.Application`)
Orchestrates business use cases through explicit commands and queries. Owns application operations, specifications, authorization requirements, immutable request/result contracts and entity-to-response mapping.
* **Strict Rule**: Validators are manually instantiated (no reflection/DI magic). Repositories return entities, never API DTOs.

### 3. Persistence & Infrastructure (`Explore.Persistence`, `Explore.Infrastructure`)
* **Persistence**: Implements database DbContext, entity type configurations, multi-tenant global query filters, and EF Core migrations.
* **Infrastructure**: Implements external adapters: [Email SMTP](../communications-and-notifications/email-smtp.md), [Storage Providers](../integrations-and-ai/storage.md), [Stripe Payments](../events-and-ticketing/paid-events-and-payouts.md), and [AT Protocol Federation](../federation-and-open-protocols/at-protocol-and-bluesky-jetstream.md).

### 4. API & BFF (`Explore.API`, `Explore.Blazor`)
* **`Explore.API`**: Thin REST controllers that invoke application operations and assemble [Server-Issued HAL Links](../security-and-identity/authorization.md#the-golden-rule-of-client-ui-affordances).
* **`Explore.Blazor`**: Blazor WebAssembly UI and Backend-for-Frontend (BFF) managing encrypted session cookies and proxying API calls.

---

## Core Invariants

* **Identifiers**: Aggregates use UUIDv7 `Guid`; lookup tables use `int`; pagination cursors use `long`.
* **Endpoints**: GET requests default to `[AllowAnonymous]`; state-mutating commands require `[Authorize]`.
* **Concurrent edits**: When an endpoint requires `If-Match`, send the observed non-empty concurrency GUID in double quotes, for example `If-Match: "0194d714-6800-7000-8000-000000000001"`. Bare GUIDs, weak tags, wildcard/list values, and malformed quotes are rejected. If the version is stale, reload the resource before deciding whether to retry the edit.
* **Multi-Tenancy**: Tenant context resolves strictly from ambient session headers, never from untrusted request body parameters (see [Multi-Tenancy Architecture](../security-and-identity/multi-tenancy.md)).
* **Outbox Reliability**: Side effects (email dispatch, webhooks, search indexing) commit to transactional outboxes within the same database transaction (see [Architecture & Request Flows](../getting-started/architecture-and-request-flows.md#2-write-command-flow)).

---

## Related Guides & Next Steps

* **[Local Development Guide](local-development.md)** — Set up your developer environment.
* **[TUnit Testing Conventions](tunit.md)** — Authoring unit and integration tests.
* **[Authorization & HAL Affordances](../security-and-identity/authorization.md)** — Understand why the server issues action links.
* **[Architecture & Request Flows](../getting-started/architecture-and-request-flows.md)** — Detailed sequence diagrams of the CQRS pipeline.
