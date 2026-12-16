---
doc_type: decision
owner: platform-persistence
last_verified: 2026-12-15
---

# Primary database credentials for independent and hardened deployments

> **Status:** Product direction accepted 2026-12-15. **Not implemented.**
> **Scope:** PostgreSQL primary application database. Separate delivery after restoration.
> **Owners:** Persistence and security maintainers

## Decision

A community running its own server should be able to supply **one database login**
without maintaining an additional secret for each new feature. ISLAMU's own
deployment needs the opposite guarantee: a request running under one purpose
cannot silently acquire the privileges of another.

| Deployment | Intended operator experience | Security boundary |
|---|---|---|
| Standalone SQLite | No database login, as today | One replica and protected local files; not a third credential profile |
| Independent PostgreSQL self-host | Explicit `Unified`: one username and one password for the primary database, including initialization | One principal for the application; broader access within that database |
| Hardened self-host | `Separated`: Configurator prepares independent credentials for the selected purposes | Distinct database principals, minimum grants and live verification |
| Official ISLAMU instance | **Enforced `Separated`** with credentials managed through Infisical | No shared-login startup, even if a configuration file requests it |

This concerns **primary database logins**, not all installation secrets. External
identity, privacy-erasure storage, signing keys and other services retain their
own configuration and recovery boundaries. `Global` is an application purpose,
not the name of the shared account.

## What exists today

`PrimaryDatabaseRole` has 11 entries on `develop` at `9dbb268a6d`. The December 15
restoration candidate (including unpublished edits) has 17. It adds ConfiguredSetup,
EventTagMutation, AtprotoSignIn, AtprotoEnrollment, PublicEventRead and EventCreation.
Its `BenchmarkDatabaseConfiguration.BindOwnedPostgreSql` enumerates all purposes
and requires distinct usernames and passwords. The application conditionally registers
some capabilities. Neither count is a fixed deployment contract or an inventory of
ISLAMU's live secrets.

`PrimaryDatabaseConfiguration` binds role-specific credentials.
`PersistenceServicesRegistration` rejects the same Runtime and Global server login;
PostgreSQL enrollment and purpose factories also rely on caller identity. Repeating
one password or changing only the binder is not a supported configuration.
See [current operator requirements](../../public/documentation/readme/configuration-and-operations/environment-variables.md#independent-database-credentials).

## Proposed configuration contract

`Database:CredentialTopology` (`DATABASE_CREDENTIAL_TOPOLOGY`) selects
`PrimaryDatabaseCredentialTopology` before migration or application startup.
The following names describe the **future** contract, not working setup instructions.

- `Separated` is the safe default when no profile is selected. Require each selected
  purpose's independent fields. Missing tenant-retirement credentials, for example,
  cause a configuration failure, never a fallback to Runtime or a shared secret.
- Only an explicit `Unified` on an eligible independent deployment accepts
  `DATABASE_USERNAME` and `DATABASE_PASSWORD`. Reject blank, partial, conflicting
  or mixed credential sources in either profile. No optional per-role overrides,
  separate migrator override or third role-switching profile in the first version.
- Official and hardened deployment policy is enforced independently of the requested
  profile. API, workers, setup and migrator agree before any work starts. A startup
  process cannot rely on editable branding, a public disclosure flag, missing secrets
  or a database read made with the very credentials it is deciding whether to admit.
  If policy cannot be established, refuse Unified.
- Show the effective profile at startup and in authorized diagnostics and admin
  status. Show a clear warning about shared authority. Never emit login details,
  connection strings or secret values (`INV-SECRET-001`).

## What the two profiles can and cannot promise

Keep the same application operations, purpose factories, tenant-bound leases,
authorization, database tenant isolation, transactions, audit and outbox behavior
(`INV-TENANT-001`, `INV-PERSIST-002`). Use the [EF-first architecture](ADR-application-owned-persistence.md).
The choice changes how storage authority is established, not who may retire a
tenant, issue a key or read private data through Event.

With one shared login, the database cannot identify which logical factory made a
request from the login alone. A permission needed for retirement or schema changes
is therefore within that login's potential reach during ordinary serving. This is
not equivalent to Separated. Limit the account to Event's database, not server-wide
administration. Do not silently drop tenant protections, verifier checks or
direct-call denials. Identify what each current check proves and test the applicable
guarantee under each profile. Where a necessary boundary cannot be preserved,
keep that combination unavailable pending a security decision.

Before delivery, resolve the independent hardened-policy source, the minimum
initialization and serving privileges, and safe profile changes against already
provisioned storage. Until that review and real PostgreSQL evidence exist, the
current separate-login contract applies. This decision does not change the
restoration or guard-cost acceptance gates.
