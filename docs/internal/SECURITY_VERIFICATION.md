# Security Verification and Evidence Boundaries

The security workstream distinguishes source inventory, executed test evidence
and release admission. None can substitute for another.

## Source inventory

`eng/security/security-control-register.json` retains all 209 reference
identities, 53 functional families, 50 scenarios and 22 bug/vulnerability
classes. Initial source-assessment dispositions are:

| Initial disposition | References |
| --- | ---: |
| Protected | 95 |
| Vulnerable | 5 |
| Improvable | 25 |
| Unverified | 43 |
| Not applicable | 41 |

These are qualified findings from the maintained assessment at its recorded
source revision. They are not counts of passing security tests. Every runtime
final disposition remains explicitly unset until its owning boundary produces
reviewable evidence. Historical API-key issuance is a separate delivered
receipt, not closure of every integration-credential reference.

The catalogue maps references to current executable phases and scenarios.
Preserved historical task aliases are provenance, not a runtime compatibility
layer. Profiles, code/artifact identity, concrete execution, non-applicability
and operator evidence require their actual inventory and receipts.

Verify catalogue identity completeness and refusal of unearned closure:

```bash
dotnet run --project eng/release/src/ISLAMU.ReleaseEngineering/ISLAMU.ReleaseEngineering.csproj --configuration Release -- verify-security-register eng/security/security-control-register.json
```

This command verifies the source-inventory contract. It cannot certify a
candidate's security.

## Runtime applicability dimensions

The catalogue records three deployed compositions: dedicated API, split
browser/BFF with YARP, and combined Standalone with its in-process API bridge.
OpenAPI generation is a fourth composition case, not a deployed host.
Contract, RealRuntime, Stress and Security are independent test profiles;
their names do not remove Testing environment exclusions.

API schemes include the MultiAuth selector, Keycloak Bearer, Local identity
and replacement, API key, managed control plane, setup, ATProto transient /
bootstrap / session, privacy receipt and admission scanner authorities.
Browser Cookies and dynamically configured Keycloak, Google and ATProto
schemes have different consumers. Registration alone proves neither endpoint
acceptance nor current resource authority. Authorization-provider selection
(`local` / `cerbos`) is a separate dimension.

The five actual database compositions are PostgreSQL, SQLite, SQL Server,
MySQL and MariaDB. EF InMemory is a test substitution. Sharing a migration
assembly does not make MySQL evidence a MariaDB receipt; SQLite cannot prove
ordinary PostgreSQL-role isolation.

`EndpointSecurityInventory` captures the compiled graph after the real host
starts, retaining unnamed, non-controller and API-description-excluded
endpoints as well as ordered declared authorization metadata. API tests
capture both enabled and disabled MCP transport. The transport's anonymous
metadata does not grant anonymous tool execution. Split-BFF and combined
capture retain browser/circuit surfaces. Scheduler and dashboard require a
non-Testing host; their omission in Testing is not proof of runtime omission
or successful worker activation.

PC-qualified provider finding/mitigation pairs and RESOURCE-qualified browser
scenarios remain separate from identically numbered API identities. Historical
provider PR references are provenance, not current phase numbers or closure.

## Selected security execution

`SecurityChangeSelection` is the native predicate used by
`.github/workflows/security-tests.yml`. It includes dedicated API
hosting/authentication, Standalone and shared BFF ingress. Missing or empty
changed-path input selects execution fail-safe. An unrelated-change no-op
remains distinct from a successful test run.

The API job runs these TUnit selections sequentially. The Security selections
have disjoint membership and together cover the original Security category.

| Report | Selector | Minimum |
| --- | --- | --- |
| `security-integration-tests.trx` | `/*/*/*/*[(Category=Security)&(Category!=SetupLive)]` | 252 |
| `cerbos-policy-contract-tests.trx` | `/*/*/*/*[Category=PolicyContract]` | 151 |
| `setup-live-security-tests.trx` | `/*/*/*/*[(Category=Security)&(Category=SetupLive)]` | 41 |

The SetupLive step keeps the complete shared fixture together. It runs after
the previous step succeeds or fails, except on cancellation. Failure of any
selection fails the job. The summary distinguishes present and missing reports.
A timeout can leave no TRX. The artifact upload retains available diagnostics
even when another selection failed.

## Checking evidence for a candidate

Match the tested SHA, run and attempt to the candidate before interpreting
`security-test-evidence-api` or `security-test-evidence-distributed`. A PR
merge revision and a branch head can differ. Check the actual counts, failures,
skips and required methods in each TRX. The release tool checks the registration
of three API and five distributed selections with `verify-security-register`.
The setup witnesses cover anonymous denial and restoration of the original
principals, memberships and lookup data.

The workflow uploads TUnit reports directly. The retired
`produce-security-execution` command cannot turn those reports into a candidate
sidecar. A successful registration check or a diagnostic upload alone proves
neither successful execution nor production security. The API tests use the
Testing host. Separate provider, migration, architecture, non-Testing host,
operator, browser and trusted provenance checks remain necessary.

## Pinned standards and framework provenance

The register pins **ASVS 5.0.0**, targets L2 with explicitly selected L3
requirements, and retains 67 independently verified identifiers with their
normative sources. Source applicability is recorded; runtime verification
remains unverified until the owning boundary executes. Host prerequisites describe source-qualified
participation, including browser flows that depend on API validation; they
do not assert that each host independently implements every requirement.
This is a selected applicability register,
not a complete ASVS assessment or certificate.

The minimum evidence union includes native catalogue/selection/admission
tests, actual enabled host graphs and transport tests, the owning Domain and
Application invariants, real affected relational-role/provider behavior,
worker lifecycle and middleware execution, and required operator/browser
receipts. Run the affected boundary before delivering its slice; aggregate
the complete supported-provider/migration/architecture union at programme
exit. A passing catalogue or a two-lane CI packet cannot substitute for that
union. A no-op and a zero-test run supply no selected assurance.

Research used Tavily MCP and Context7 MCP on 2026-10-07. The retained handoff
contains functional requirements, necessary public interface identifiers and
URLs, not external implementation code or copied expressive structure.

- [OWASP ASVS and version-qualified identifiers](https://owasp.org/www-project-application-security-verification-standard/)
- [Microsoft endpoint collection](https://learn.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.routing.endpointdatasource)
- [Endpoint metadata](https://learn.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.http.endpoint.metadata?view=aspnetcore-10.0)
- [OpenAPI exclusions](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/openapi/include-metadata)
- [JWT issuer, signature, audience and expiry validation](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/configure-jwt-bearer-authentication)
- [Protected-payload lifetime](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/consumer-apis/limited-lifetime-payloads)
- [Data Protection key expiry and revocation](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/key-management?view=aspnetcore-10.0)

Endpoint routing metadata includes surfaces excluded from OpenAPI, but does
not automatically enumerate middleware-only or upstream infrastructure.
Inventory those boundaries separately. A valid token signature does not
establish receiving-service or object/tenant authority. Expired decryption
keys and revoked keys have different semantics; rotation alone is not
credential revocation.
