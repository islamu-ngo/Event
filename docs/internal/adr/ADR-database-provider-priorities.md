---
doc_type: decision
owner: platform-persistence
last_verified: 2026-12-15
---

# Primary database priorities for pre-release Event

> **Status:** Accepted, 2026-12-15
> **Audience:** Maintainers, contributors and deployment owners
> **Scope:** Primary application storage, not external identity or privacy-erasure storage

## Decision

Focus product development and deployment guidance on **PostgreSQL and SQLite**.
Choose between them by how the community operates Event.

| Deployment | Primary database | What we prioritize proving |
|---|---|---|
| Server or Split deployment, including multi-tenant hosts | PostgreSQL | Production roles, tenant isolation, concurrent writes, migrations and recovery on the real server |
| Small self-hosted Standalone deployment | SQLite | One replica, durable local storage, startup, migrations, the bounded workload and restore |
| A deployment requesting SQL Server, MariaDB or MySQL | Deferred, each considered separately | No new adoption recommendation or commitment to feature parity until qualified |

This is a product priority, not a release certificate. It changes no configuration value,
database default, supported credential topology, migration, test selector or workflow.
The [operator guide](../../public/documentation/readme/self-hosting/README.md)
describes the deployment choices.

Database choice and credential separation are different decisions. The
[credential topology decision](ADR-primary-database-credential-topology.md)
sets the future one-login self-hosting goal while preserving separate logins
for hardened and official deployments. It is not a configuration option today.

## Why limit the active set?

An organizer needs to create an event, read it back and open registration safely.
Every additional engine needs evidence for the same journey under different locking,
query translation, migration and permission behavior. Before external adoption, proving
every new feature on five engines competes with finishing those journeys. PostgreSQL
covers the server path; SQLite keeps a small community from having to operate a database
service. Removing the other adapters now would add migration work without improving either.

## Engineering consequences

- Keep the [application-owned persistence boundary](ADR-application-owned-persistence.md).
  Prefer readable C#, EF Core and LINQ. Simplify a query when working on the feature
  that owns it. Keep native SQL limited to a documented storage capability gap, not
  authorization policy or business workflows (`INV-PERSIST-001`, `INV-PERSIST-002`).
- Preserve tenant isolation, least privilege, live checks, atomic writes and outbox
  effects. Replacing a safeguard requires equivalent evidence on the affected path.
  A slow check by itself is not evidence that its protection is redundant.
- Test business outcomes, real provider behavior and consequential denial cases.
  Apply the [existing acceptance rules](../OPERATIONS_REFERENCE.md#1-verification)
  to what actually ships. Existing selectors, migrations and CI coverage for deferred
  engines remain visible. A passing build is not proof of an unrun engine, and a
  deferred roadmap item does not excuse a regression or failed required job.
- Favor end-to-end event discovery, organizing and registration work over speculative
  abstractions. Take broader infrastructure work only for a demonstrated blocker,
  safety obligation or measured operational need. No blanket persistence rewrite.

## When to revisit

Reconsider one engine when a real deployment cannot reasonably use either active
choice and a maintainer can own it. Before recommending it, document the topology,
prove clean and repeated migrations, isolation, concurrency, backup and restore, and
exercise the affected user journeys against that engine. Budget its CI cost and
update the public and internal guidance together (`INV-DOC-001`). Test MariaDB and
MySQL separately even where they share tooling. Changes to required workflow coverage
need their own review and failure evidence (`INV-GOV-003`), not a wording change here.
