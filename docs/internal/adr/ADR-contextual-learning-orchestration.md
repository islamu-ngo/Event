# ADR: Contextual Learning Orchestration, Announcement Editions, And Dedicated Tenant Retirement

> **Audience:** Contributors | Architects | Operators | AI agents
> **Status:** Accepted
> **Owner:** Platform / Blazor / Persistence
> **Last Verified:** 2026-12-02
> **Source Anchors:** `src/Explore.Domain/Learning/`, `src/Explore.Application/Features/Learning/`, `src/Explore.Infrastructure/Services/HumanLearningMutationPreparation.cs`, `src/Explore.Persistence/Database/TenantRetirementDbContextFactory.cs`, `src/Explore.Persistence/Schema/ProviderPrimitives/PostgresTenantRetirementPermissions.cs`, `src/Explore.Persistence/Schema/ProviderPrimitives/PostgresLearningPermissions.cs`, `src/Explore.Blazor.Client/Services/Learning/`, `docs/internal/CONTEXTUAL_LEARNING.md`, `docs/internal/PRIVACY_ERASURE.md`, `docs/internal/adr/ADR-application-owned-persistence.md`

## Context

Contextual tenant onboarding spans four tightly coupled concerns that previously lacked a unified ownership boundary:

1. **Private learning & contextual workspace tours**: Active tenant members need optional authored exercises, permanent Help, and contextual tours across Shell, Studio, Event Management, and Normal AI without granting production permissions, executing real side effects, or embedding private state in public prerendering.
2. **Announcement publication & dismissal reliability**: Numeric announcement revisions could drift across visibility toggles, imports, or concurrent refreshes, and guest browser dismissals needed strict separation from authenticated account history.
3. **Privacy erasure & moderation actor custody**: Account erasure must remove private learning records across all tenants and unlink erased human references from moderation case receipts/grants/policies without losing anonymous charge-anchor or duplicate-intake accounting.
4. **Physical tenant retirement on least-privilege PostgreSQL**: Native PostgreSQL storage contracts intentionally deny ordinary `Runtime` logins `DELETE` on `tenants` and direct mutation on protected discovery tables, while extending the instance-wide `Global` credential with destructive tenant-deletion privileges would conflate unrelated administrative blast radii.

## Decisions

### 1. Application-Owned Learning Semantics; Renderer-Only Tour Host

- **Domain & Application** own authored learning plans, semantic tour progress (v2 contract with `Progress`, `Complete`, `Skip`, `Interrupt`, and `Snooze` actions rather than ordinal step indexes), tenant guidance policy, claim leases, required administrator acknowledgements, and final admission.
- **Blazor UI** consumes generated API contracts through scoped BFF/service facades (`LearningClientService`) and gates every action strictly on server-issued HAL `_links` rather than client-side role checks.
- **GuideFlow (`1.0.1`)** is pinned strictly as a presentational tour renderer (`LearningTourHost`). Event retains all claims, durable progress, and single-coordinator context arbitration; the renderer holds zero storage, network, or authorization authority.
- **Six isolated authored exercises** (including shared-chat AI simulation via explicit `AiPresentationMode` on `DemoAiConversation`) never contact production AI providers, publish events, invite attendees, or write production operational tables. Practice ID mismatches against the active context or recipe fail closed with `NotFoundException` (HTTP 404) rather than throwing unmapped server errors.
- **Refresh ordering & single-attempt reconciliation**: `MainLayout` binds tenant ownership before dock hydration opens the `RequiresContextRefresh` consumer so synchronous notifications cannot trigger duplicate initial reads. Uncertain writes require explicit read-only reconciliation rather than automatic replay.

### 2. Server-Issued Material Editions For Announcements

- Announcement publication, manifest import, and dismissal operate on server-issued **material editions** bound to qualified source observations instead of numeric revisions.
- Pure visibility toggles preserve the current material edition; actual material changes and explicit redisplay requests mint a new edition.
- Guest dismissal markers remain tenant-local in browser storage, never merge into an authenticated account's history, and ignore ambiguous legacy markers. Unconfirmed dismissal mutations require reconciliation before re-submitting.

### 3. Native Privacy Erasure For Learning And Unlinked Moderation Actors

- Private learning roots and children participate in the serializable privacy-erasure workflow (`ILearningPrivacyErasureStore`, `PrivacyErasureApplier`) across all tenants, including covered replay and native PostgreSQL execution.
- Moderation intake acknowledgements, target receipts, read grants, revocation receipts, and target policies represent erased actors via explicit nullable actor columns and state flags (`CallerErased`, `IssuerErased`, `AdministratorErased`, `ChangedByErased`, `ModerationCaseIntakeDisposition`). `EraseCaseActorsInTenantAsync` unlinks erased users across all tenants (including archived tenants and former memberships) inside the existing serializable transaction while retaining anonymous duplicate-intake and charge-anchor accounting without granting live read or replay authority.
- Shared MySQL/MariaDB primary migrations map bounded moderation narrative columns (`2048..8192` chars) to `TEXT` with explicit `CHAR_LENGTH(...)` check constraints so InnoDB's 65,535-byte row-width limit is preserved without weakening length invariants or server settings.

### 4. Dedicated `TenantRetirement` Database Purpose

- Following [ADR: Application-owned authority and EF-first persistence](ADR-application-owned-persistence.md), C# remains the sole authority for tenant-deletion authorization, workflow, concurrency coordination, and completion (`DeleteTenantCommandHandler` → `HumanTenantMutationPreparation.ExecuteDeletionAsync` → `TenantRepository.DeleteHumanAsync`).
- Physical human tenant deletion uses a dedicated sixth PostgreSQL database credential, `PrimaryDatabaseRole.TenantRetirement` (`TenantRetirementDbContextFactory`, `PostgresTenantRetirementPermissions`, `PostgresTenantSessionInterceptor.ForTenantRetirement`, and a distinct required sixth login in `PostgresNativeQueueEnrollment`).
- Three concerns remain strictly separated:
  1. **Database credential**: Dedicated `TenantRetirement` role with fixed least-privilege storage rights for tenant deletion and discovery cleanup; neither `Runtime` nor `Global` grants are widened.
  2. **Authorization route**: Original ambient request scope (instance or exact tenant) pinned across rollback retries and verified through purpose `4` (`PolicySourceSetPurpose.TenantRetirement`) on all four native human/policy source contracts (`PolicySourceSet`, `HumanPrincipalSource`, `HumanAuthorizationRoute`, `HumanSupportAccessSource`), with `CompareFinal` anchored to the acquired principal's session and exact post-deletion tenant projection (`WithoutRetiredTenant`).
  3. **Destructive target**: Exact `DeleteTenantCommand.Id` retained by the private prepared mutation, never substituted for the caller's authorization route.

### 5. PostgreSQL Catalogue Composition & Read Batching

- Optional PostgreSQL capability catalogue proofs (such as guidance co-located with branding) compose the source-owned absent-or-complete proof independently so zero-privilege partial-removal states cannot bypass verification.
- Multi-table catalogue readiness predicates are factored via `MATERIALIZED` CTEs and Boolean factoring, installer DDL runs sequentially inside one atomic transaction with exception-safe savepoint rollback, and `LookupDataCache` reads all 17 lookup tables inside a single serializable `GlobalLookupCatalogueProviderOperations.ReadBatchAsync` readiness scope.

## Consequences

### Positive

- Optional contextual onboarding, private practice, permanent Help, and edition-backed announcements preserve strict tenant/account isolation, HAL-driven authorization, and fail-closed privacy erasure across all four supported database providers (`SQLite`, `PostgreSQL`, `MySQL`/`MariaDB`, `SQL Server`).
- Human tenant deletion executes natively on enrolled least-privilege PostgreSQL without weakening `Runtime` protections, widening `Global` credentials, or moving workflow logic into SQL routines.
- Catalogue readiness and lookup snapshot refresh avoid redundant per-table serializable attestations and multi-copy SQL AST expansion.

### Trade-Offs And Explicitly Deferred Follow-Ups

- Deploying PostgreSQL requires provisioning the sixth `TenantRetirement` credential alongside the five existing roles (documented in `.env.example`, `docker-compose.yml`, `docs/internal/CONFIGURATION.md`, `docs/internal/SECRETS.md`, and the paired public self-hosting guides).
- Current development migrations use rebaselined fresh-store initial catalogs; upgrading older pre-release development databases in place is explicitly unsupported during greenfield development.
- The following acceptance items are **not** claimed complete by this ADR or PR #85 and remain explicitly tracked in the local `develop` backlog (`dev/backlog/`):
  - Remaining live hosted browser QA on the current tree (4th tour context `NormalAi`, refreshed Studio/Event Management tours, actual 400% browser zoom, fresh RTL pass, hosted Auto/Server/WASM render-mode transitions, and live announcement-bar + tour coexistence).
  - Human comprehension acceptance (`dev/backlog/contextual-tenant-onboarding-human-comprehension-acceptance.md`).
  - Screen-reader testing and optimization (`dev/backlog/screen-reader-testing-and-optimization.md`).
  - Optional secondary independent persistence/RLS MAD review for `TenantRetirement` (first authorization/custody reviewer completed and fixed Red → Green; secondary reviewer hit provider HTTP 429 quota and was covered by direct line-by-line audit plus live PostgreSQL contract suites).
  - SonarCloud S2077 review on provider-delimited structural SQL identifiers (explicitly deferred by the developer; non-required on `develop`).
