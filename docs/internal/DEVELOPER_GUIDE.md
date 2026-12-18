# Developer Orientation & Mental Model Guide

> **Audience:** Contributors | Developers | Evaluators | AI agents
> **Status:** Mixed
> **Owner:** Contributor Experience
> **Last Verified:** 2026-12-17
> **Source Anchors:** [Architecture](ARCHITECTURE_OVERVIEW.md), [Event lifecycle](../../src/Explore.API/Controllers/EventLifecycleController.cs), [Key issuance](API.md#bounded-key-issuance-and-metadata-recovery), [Quick reference](QUICK_REFERENCE.md)

**Start here:** [Event draft → publish](#create-or-publish-an-event) · [API key issuance → recovery](#issue-or-recover-an-api-key) · [Focused checks](#focused-pilot-checks) · [Current contract and restoration targets](#pilot-decisions)

> **[Request flows](REQUEST_FLOWS.md) Flow 1 is conceptual.** Its route, draft outbox and response are stale. [EventLifecycleController.Create](../../src/Explore.API/Controllers/EventLifecycleController.cs) accepts `POST /api/Event` and returns `201` with `BaseCommandResponse<Guid>`, not an `EventDto` with links. Saving a draft does not enqueue publication fanout.

Welcome to **ISLAMU Event**! If you are a developer looking to contribute to this codebase without needing an AI agent or getting lost in 80+ reference documents, this guide is your starting point.

---

## 1. The 5-Minute Mental Model

ISLAMU Event is a self-hostable, multi-tenant event management and discovery platform built with **.NET 10**, **C# 13**, and **Blazor WebAssembly**. 

```
                               ┌─────────────────────────────┐
                               │   Browser (Client WASM)     │
                               │   Interactive UI & Pages    │
                               └──────────────┬──────────────┘
                                              │ HTTP / Cookies
                                              ▼
┌─────────────────────────┐    ┌─────────────────────────────┐    ┌─────────────────────────┐
│   Keycloak (OIDC)       │◄───┤  Explore.Blazor (BFF Host)  │───►│   Cerbos PDP (Authz)    │
│   Identity & Auth       │    │  Auth Session & YARP Proxy  │    │   Fine-Grained Policies │
└─────────────────────────┘    └──────────────┬──────────────┘    └────────────┬────────────┘
                                              │ HTTP + Bearer Token            │
                                              ▼                                │
                               ┌─────────────────────────────┐                 │
                               │   Explore.API (Backend)     │◄────────────────┘
                               │   Middleware + Native CQS   │
                               └──────────────┬──────────────┘
                                              │ EF Core (Multi-Tenant)
                                              ▼
                               ┌─────────────────────────────┐
                               │   PostgreSQL / SQLite / DB  │
                               │   Data + Outbox Tables      │
                               └──────────────┬──────────────┘
                                              │ Polling / Dispatch
                                              ▼
                               ┌─────────────────────────────┐
                               │   Quartz / Outbox Worker    │
                               │   Emails, Webhooks, Sync    │
                               └─────────────────────────────┘
```

### Core Architecture Concepts
1. **Clean Architecture with Inward Dependencies**:
   - `Explore.Domain`: Entities and business rules (zero external dependencies).
   - `Explore.Application`: Native CQS commands/queries, handlers, validators, DTOs, and repository interfaces.
   - `Explore.Persistence` & `Explore.Infrastructure`: EF Core DbContext, repositories, S3 storage, email delivery, and external integrations.
   - `Explore.API`: The backend host, controllers, middleware pipeline, and composition root.
2. **Backend-for-Frontend (BFF) Pattern**:
   - The browser never stores raw API tokens in `localStorage`.
   - `Explore.Blazor` (Server) handles OIDC login with Keycloak and stores tokens in secure, encrypted HTTP-only session cookies.
   - It proxies API requests to `Explore.API` via YARP, injecting the Bearer token and `X-Tenant-Slug` header automatically.
   - `Explore.Blazor.Client` (WebAssembly) runs in the browser and calls endpoints using a generated typed client (`IEventApiClient`).
3. **HATEOAS / HAL-Driven UI Affordances**:
   - The frontend **never** inspects user roles or permissions to show or hide "Edit" / "Delete" buttons.
   - The API evaluates Cerbos permissions on the fly and embeds hypermedia affordances (`_links.edit`, `_links.delete`) in the response JSON.
   - If `_links.edit` exists, the UI renders the Edit button; if absent, the button is not rendered.
4. **Multi-Tenancy by Default**:
   - Follow the [tenant boundary](OPERATIONS_REFERENCE.md#4-multi-tenancy-inv-tenant-001) from trusted context to the selected database scope. Query filters alone do not prove authorization.
5. **Transactional Outbox Pattern**:
   - For [event publication](#create-or-publish-an-event), the transaction records work for later dispatch. [Key issuance](#issue-or-recover-an-api-key) uses a receipt instead of replaying a response.

---

## 2. Role-Based Onboarding Roadmaps

Depending on what you want to work on, follow these curated paths:

### 🅰️ Backend Developer Roadmap
If you are adding business logic, database entities, background workers, or API endpoints:
1. **Read Core Architecture**: [ARCHITECTURE_OVERVIEW.md](ARCHITECTURE_OVERVIEW.md) — understand the Clean Architecture layers and dependency directions.
2. **Trace a write**: Follow [event creation and publication](#create-or-publish-an-event) through native commands and persistence.
3. **Follow the Blueprints**: [CONTRIBUTOR_RECIPES.md](CONTRIBUTOR_RECIPES.md) — step-by-step recipes for creating entities, CQRS handlers, and API controllers.
4. **Learn EF Core Invariants**: [CODEBASE_INSIGHTS.md](CODEBASE_INSIGHTS.md#2-dbcontext-pooling-property-injection-and-partial-class-decomposition) — understand pooled DbContext factory, property injection, and named query filters.
5. **Testing**: [TESTING.md](TESTING.md) — write unit tests with TUnit and integration tests with Testcontainers.

### 🅱️ Frontend / Blazor UI Developer Roadmap
If you are building pages, dialogs, forms, or navigation in Blazor:
1. **Read UI Architecture**: [BLAZOR.md](BLAZOR.md) — understand the Blazor Server BFF + WASM Client hybrid architecture.
2. **Master Design System & CSS**: [DESIGN_SYSTEM.md](DESIGN_SYSTEM.md) — learn the 6-tier CSS `@layer` system, `var(--isl-*)` tokens, and MudBlazor component wrappers.
3. **Understand Action Affordances**: [REQUEST_FLOWS.md](REQUEST_FLOWS.md#2-flow-2-query-read--hateoas-affordance-flow-read-operations) — learn how HAL `_links` control button visibility.
4. **DTO Sync Workflow**: [CONTRIBUTING.md](CONTRIBUTING.md#dto-change-workflow-api--blazor-client) — understand how the NSwag generated client (`IEventApiClient`) stays in sync with API OpenAPI schemas.

### 🅲 Full-Stack Contributor Roadmap
1. Start with this guide and [ARCHITECTURE_OVERVIEW.md](ARCHITECTURE_OVERVIEW.md).
2. Trace [event creation](#create-or-publish-an-event) and [Flow 2 (query)](REQUEST_FLOWS.md#2-flow-2-query-read--hateoas-affordance-flow-read-operations).
3. Use [CONTRIBUTOR_RECIPES.md](CONTRIBUTOR_RECIPES.md) to implement your feature across all layers from Domain to Razor components.
4. Verify your change using the [Pull Request Checklist](CONTRIBUTING.md#pull-request-checklist).

### Tracking Your Work (All Roles)
Maintainers track work in a single Plane project, `EVENT`. If your change has a work item, name the branch `feat/EVENT-XXX-<slug>` and add `Refs: EVENT-XXX` to your commits so Plane links them automatically. Before proposing new tracked work, read the [work-item taxonomy standard](project-management/work-item-taxonomy-and-granularity-report.md): one completable vertical deliverable per item, one item per separately merged pull request (a multi-PR change gets a parent with one Sub-item per PR), with tests and docs inside its Definition of Done. External contributors start from a GitHub Issue or Discussion instead; maintainers promote accepted work into Plane.

---

## 3. The 8 Unbreakable Invariants ("Gotchas")

Use these examples for orientation. The [invariant registry](INVARIANTS.md) identifies each rule, owner and actual enforcement status. Choose [checks by change scope](OPERATIONS_REFERENCE.md#1-verification).

| # | Rule | Why It Matters | What to Do Instead |
|---|---|---|---|
| 1 | **Repositories return Entities, NEVER DTOs** | Repositories belong to persistence/domain boundaries; DTO projection belongs in Application handlers. | Return `Event`, map to `EventDto` inside `GetEventDetailsRequestHandler`. |
| 2 | **Validators validate DTOs and are manually instantiated** | FluentValidation validators live under `Explore.Application/DTOs/<Entity>/Validators/`, inherit `AbstractValidator<TDto>`, and are never in DI. Commands wrap the DTO (`request.EventDto` / `request.Dto`). | In handler: `var validator = new CreateEventDtoValidator(...); var result = await validator.ValidateAsync(request.EventDto, ct);`. |
| 3 | **UI buttons are gated by HAL `_links` presence** | Security decisions stay on the server. Clients must never inspect JWT claims/roles to toggle UI controls. | Use `@if (eventDto.Links?.ContainsKey("edit") == true) { <MudButton ... /> }`. |
| 4 | **DbContext uses Property Injection for Scoped Services** | `ExploreDbContext` uses a pooled context factory for performance. Constructor injection of scoped services fails. | Properties `TenantContext` and `CurrentUserService` are set post-resolution; always handle potential `null` during migrations. |
| 5 | **Strict Primary Key Types** | ID types must follow domain standards across all tables. | Use `Guid` (UUIDv7) for aggregate roots, `int` for static lookup tables, `long` for outbox cursors. |
| 6 | **Never Hand-Edit EF Core Migrations** | Migrations and model snapshots are generated compiler artifacts. | Modify entity configuration, then run `dotnet ef migrations add <Name>`. |
| 7 | **Strict CSS `@layer` & Logical Properties** | CSS isolation prevents style collisions across MudBlazor and custom components. | Never use bare `.mud-*` selectors outside `mudblazor-overrides.css`; use CSS logical properties (`margin-inline-start` instead of `margin-left`). |
| 8 | **DTO Change Sequence (API → Client)** | The Blazor WASM client generates API client code from `schemas/openapi_islamu-event.json`. | 1. Update Application/API DTOs<br>2. Build `Explore.API` (regenerates OpenAPI schema)<br>3. Build `Explore.Blazor.Client` (regenerates NSwag client)<br>4. Update Razor pages. |

---

## 4. Codebase Navigation Compass

### Create or publish an event

[Published program contract](../public/documentation/readme/events-and-ticketing/publication-and-sessions.md#preparing-a-program-during-event-creation) · [Pilot decisions](#pilot-decisions) · [Outbox ADR](adr/ADR-002-outbox-pattern.md) · [Federation ADR](adr/ADR-015-atproto-event-federation-ownership.md)

Start at [EventLifecycleController](../../src/Explore.API/Controllers/EventLifecycleController.cs). Both actions require authentication. The command chooses the permission; the persistence boundary checks whether the write can still commit.

1. **New graph:** `POST /api/Event` → `Create` → `CreateEventDraftRequestDto.ToCreateEventDto()` → [CreateEventCommand](../../src/Explore.Application/Features/Events/Requests/Commands/CreateEventCommand.cs) (`create`, proposed organization/group) → [CreateEventCommandHandler.ExecuteAsync](../../src/Explore.Application/Features/Events/Handlers/Commands/CreateEventCommandHandler.cs). `CreateEventDtoValidator` checks the graph; `IEventActorResolver` resolves the publisher. `EventStatusId` selects Draft by default or Published **inside this handler**, not via another POST.
2. **Create transaction:** [EventRoleAssignmentMutationBoundary.ExecuteCreationAsync](../../src/Explore.Persistence/Services/EventRoleAssignmentMutationBoundary.InitialCreation.cs) repeats create authorization, locks submission/approval settings and rechecks human, tenant, privacy, publisher and graph. `EventRepository` and child repositories save together, including an `EventOwner` assignment except for community reports. Direct publication also checks approval policy, readiness and moderation through commit.
3. **Saved draft:** `POST /api/Event/{id}/publish` → `Publish` → [PublishEventCommand](../../src/Explore.Application/Features/Events/Requests/Commands/PublishEventCommand.cs) (`publish` on that event) → [PublishEventCommandHandler](../../src/Explore.Application/Features/Events/Handlers/Commands/PublishEventCommandHandler.cs) → [EventPublicationExecutor.ExecuteAsync](../../src/Explore.Application/Features/Events/EventPublicationExecutor.cs) in `Ordinary` mode. `PublishEventRequestDtoValidator` requires `ExpectedConcurrencyStamp`. Under settings locks, [EventPublicationMutationBoundary.ExecuteAsync](../../src/Explore.Persistence/Services/EventPublicationMutationBoundary.cs) owns the transaction and rechecks identity, tenant, privacy, authority sources and moderation. The executor reloads the event, checks stamp, transition, visitor policy, approval and readiness including locations, then updates it. `approve-publish` is a separate permission.
4. **Effects:** Both publication paths write notification fanout via `IOutboxRepository` and ask `AtprotoEventPublicationPlanner.PlanEventAsync` for eligible PDS sync in the same transaction. After an uncertain create, reconcile managed events rather than resubmitting. For a known ID use authenticated [GET `/api/Event/{id}/management-detail`](../../src/Explore.API/Controllers/EventManagementReadController.cs), not public discovery.

**[Focused checks](#focused-pilot-checks):** [CreateEventDraftGraphTests](../../tests/Event.Persistence.IntegrationTests/Repositories/CreateEventDraftGraphTests.cs) uses `NativeDraftGraphAuthentication` and fresh contexts for owner, schedule, visibility, foreign isolation and rollback. [EventPublicationModerationMutationTests](../../tests/Event.Persistence.IntegrationTests/Moderation/EventPublicationModerationMutationTests.cs) exercises both modes (positive outbox count, not exact effects). [RealRuntimeApiFixture](../../tests/Event.API.IntegrationTests/Features/ApprovePublishEventRealRuntimeTests.cs) contrasts ordinary refusal with privileged approval and one fanout. Protect `INV-TENANT-001`, `INV-PERSIST-002`, `INV-PERSIST-003`.

### Issue or recover an API key

[Published issuance contract](../public/documentation/readme/security-and-identity/authentication.md#api-key-issuance-and-lost-response-recovery) · [Pilot decisions and tenantless discrepancy](#pilot-decisions) · [Authorization ADR](adr/ADR-001-authorization-provider-architecture.md) · [Persistence ADR](adr/ADR-application-owned-persistence.md)

1. **Entry:** Authenticated `POST /api/ExternalApiKey` → [ExternalApiKeyController.Create](../../src/Explore.API/Controllers/ExternalApiKeyController.cs) → `CreateExternalApiKeyCommand` → [CreateExternalApiKeyCommandHandler.ExecuteAsync](../../src/Explore.Application/Features/ExternalApiKeys/Handlers/Commands/CreateExternalApiKeyCommandHandler.cs). MVC binds one `Idempotency-Key`; [IdempotencyMiddleware](../../src/Explore.API/Middleware/IdempotencyMiddleware.cs) skips generic replay. The handler checks operation syntax, platform identity, nonblank scopes and trusted tenant before incomplete-owner validation. `CheckOwnerAuthorityAsync` checks self, tenant admin, `OrganizationManage`, `GroupManage` or instance admin.
2. **Commit or recover:** `ExecuteAtCommitAsync` serializes privacy checks around a serializable `EfCoreUnitOfWork` transaction. [ExternalApiKeyIssuanceAuthority.IsAuthorizedForCommitAsync](../../src/Explore.Persistence/Services/ExternalApiKeyIssuanceAuthority.cs) fences persisted identity, active tenant and membership/owner rights. Global self-issuance instead uses [InstanceApiKeyExecutionScopeFactory.CreateIssuanceAsync](../../src/Explore.Persistence/Database/InstanceApiKeyExecutionScopeFactory.cs), `instance.api-keys.issue` (`Update`) and [InstanceApiKeyCapabilityStore](../../src/Explore.Persistence/Services/InstanceApiKeyCapabilityStore.cs).
3. **Receipt, not outbox:** Look up the principal/tenant/owner/operation fingerprint **after** reauthorization. On a miss, `CreateExternalApiKeyDtoValidator` validates new issuance; the [tenant repository](../../src/Explore.Persistence/Repositories/ExternalApiKeyIssuanceReceiptRepository.cs) or instance store saves key hash and digest receipt together. `RecoverAsync` compares normalized policy then reads usable metadata. `RecoverCommittedAsync` re-enters authority after an ambiguous non-cancellation failure.
4. **Lost response:** Only if the outcome is unknown, deliberately retry with the same operation key and unchanged policy. Never automatically replay a rejection or mint a replacement. If issuance is confirmed but the secret is lost, revoke before deliberately replacing it.

**[Focused checks](#focused-pilot-checks):** [IssuanceHost](../../tests/Event.API.IntegrationTests/Features/ExternalApiKeyIssuanceHttpTests.cs) tests MVC validation; [IngressHost](../../tests/Event.API.IntegrationTests/Features/ExternalApiKeyIssuanceIngressTests.cs) tests signed API and combined hosting. [IssuanceFixture](../../tests/Event.Persistence.IntegrationTests/Repositories/ExternalApiKeyIssuanceTests.cs) covers five owners, races and policy conflicts. Protect `INV-AUTH-001`, `INV-AUTH-002`, `INV-FAILURE-001`, `INV-TENANT-001`, `INV-SECRET-001`.

### Focused pilot checks

Start with `eng/verify doctor` on Linux. It does not install tools, build, contact services
or run tests. If the audit executable is absent or stale, use the manual routes below.
Graph coverage is unverified unless the caller reports `EVENT_VERIFY_GRAPH_HEAD` and
`EVENT_VERIFY_GRAPH_SYMBOLS=present` for a clean checkout. `EVENT_VERIFY_CSHARP=available`
and `EVENT_VERIFY_YAML=available` describe observed availability, not diagnostic results.

With the pinned SDK and [local prerequisites](OPERATIONS_REFERENCE.md#execution-profiles),
run `eng/verify scope event-creation` for lifecycle and readiness or
`eng/verify scope api-key-issuance` for receipt identity and serialization. Append `--plan`
to inspect without executing those checks. Record the run ID. `eng/verify status` lists local
observations; `eng/verify evidence RUN` inspects a run; `eng/verify resume RUN` continues only
unstarted work after verified predecessors. See [evidence limits](TESTING.md#focused-local-evidence).
Use the integration selections below for actual writes, authorization or cross-host behavior.

**Both cards:** [ApplicationServicesRegistration](../../src/Explore.Application/ApplicationServicesRegistration.cs) registers the executor and planner and calls [AddNativeOperations](../../src/Explore.Application/OperationServicesRegistration.cs) for scoped command handlers and authorization. [PersistenceServicesRegistration](../../src/Explore.Persistence/PersistenceServicesRegistration.cs) binds both mutation boundaries, repositories, unit of work, issuance authority and instance scope factory.

For code work, use the [project verification profile](../../PROJECTS.md) and [integration setup](TESTING.md). From the root, copy **one** selection below, then run the shared block. Build once per unchanged project/input. Floors count declared cases, not observed passes. Documentation-only corrections use document checks.

```bash
# Draft graph; direct publication rollback; saved draft publication
suite=Persistence; focus=CreateEventDraftGraphTests/NativeDraftCreation_PreservesNullSchedulesMetadataAndExplicitReferences; floor=3
suite=Persistence; focus=CreateEventDraftGraphTests/NativeDraftCreation_PreCommitPublicationFailureRollsBackWrittenGraphAndOutbox; floor=1
suite=Persistence; focus=EventPublicationModerationMutationTests/AbsentHumanPublishAdoptionPreservesReadyEventPublication; floor=2
# Tenantless MVC controls; signed global issuance and recovery; committed pairs
suite=API; focus=ExternalApiKeyIssuanceHttpTests/Create_WithUnresolvedTenant_RejectsTenantOwnedIssuance; floor=4
suite=API; focus=ExternalApiKeyIssuanceIngressTests/MultiTenantGlobalHostIssuesOnceAndRejectsTenantlessUserOwnership; floor=2
suite=Persistence; focus=ExternalApiKeyIssuanceTests/SameOperationRecoversOnlyCommittedMetadata; floor=5
```

```bash
project="tests/Event.$suite.IntegrationTests/Event.$suite.IntegrationTests.csproj"
dotnet build "$project" --configuration Release -m:1 -nr:false --verbosity quiet &&
dotnet test --project "$project" --configuration Release --no-build --verbosity quiet -- --treenode-filter "/*/*/$focus" --minimum-expected-tests "$floor"
```

### Pilot decisions

Source and fixture expectations at `f18a6b9246` (2026-12-17), **not executed results**. The last column describes restoration targets, not a change to the published API. Rows isolate one condition; characterize combined failures, expiry and unavailable authority at ingress before inferring precedence.

**Issuing a key is different from using one.** The [issuance contract](API.md#bounded-key-issuance-and-metadata-recovery)
and [public guide](../public/documentation/readme/security-and-identity/authentication.md#api-key-issuance-and-lost-response-recovery)
specify `400` when a tenant-bound key is requested without a trusted tenant.
The [authentication flow](API.md#external-api-keys-direct-callers) describes `404 tenant_required`
when an **existing** instance-admin key is used for a tenant-scoped API or MCP call without an execution tenant.
That middleware outcome is not the issuance contract.

| Request | Current evidence | Restoration target and durable effect |
|---|---|---|
| Create draft | Creation skips publication block; native draft fixture expects zero outbox rows. | 201; committed graph and appropriate owner, no publication fanout or public draft. |
| Create Published / publish saved draft | `CreatedAtRoute` / `Ok`; already published returns success before stamp comparison. | 201 / 200; one fanout and required federation effects, no duplicates. Verify both independently: signed management readback within 30 s, permitted discovery only, no foreign graph. |
| Stale stamp on unpublished event | `Publish` maps executor conflict separately. | 409 `event_publish_concurrency_conflict`; no partial publication or revision. |
| Direct publication not ready | Lifecycle failure is `event_publish_readiness_failed`; an unscheduled child can fail DTO validation earlier (`Sessions[0].StartTime`). | 400 with authoritative readiness code for lifecycle failure; no partial graph. Expired approval cannot authorize publication. |
| Key: unauthenticated, otherwise valid | Controller requires authentication. | 401 `authentication_required`; no owner probe, receipt or metadata. |
| Authenticated malformed header, invalid scopes or missing mandatory owner ID, including on global host | MVC `Create_WithUnresolvedTenant_RejectsTenantOwnedIssuance` supplies a valid header and nonblank scopes. Only Organization and Group omit required IDs. The handler returns early for an empty tenant, so the expected 400 and zero pairs do **not** isolate header, scope or missing-ID validation. | 400 `validation_failed`; no key, receipt or authority-dependent disclosure. Keep malformed controls separate. |
| Complete tenant-bound issuance on a global-only host | Contract and empty-tenant handler: **400**, no key or receipt. User and Tenant need no extra ID. Signed `MultiTenantGlobalHostIssuesOnceAndRejectsTenantlessUserOwnership` expects **403** for User after global issuance; it does not establish the problem code or a zero change in both tables at refusal. | **Proposed change: 403 `tenant_required`**, not a published guarantee. Cover User, Tenant and complete Organization / Group requests with `OrganizationId` / `GroupId` respectively. No inferred tenant, key or receipt. |
| Resolved but unauthorized, including revoked owner | Initial or commit authorization denies access. | 403 `forbidden`; no metadata or writes. |
| Authorized global instance admin or permitted tenant owner | New operation stores one key/receipt pair. | 200 `Issued`; raw `apiKey` only on first acknowledged creation, never stored for replay. |
| Same committed operation and normalized policy, still authorized | Receipt matches and key remains usable. | 200 `PreviouslyIssued`; same `id` and `keyId`, `apiKey = null`, no second pair. |
| Same operation, changed normalized policy / unusable key with current authority | Digest conflict / internal `not_found` mapped by [descriptor](../../src/Explore.API/ExceptionHandling/ApiProblemDescriptor.cs). | 409 `concurrency_conflict` / 404 `resource_not_found` respectively; no duplicate or secret. |
| Lost acknowledgement during **event creation only** | `ExecuteCreationAsync` → `VerifyAsync` compares the recorded graph and qualification revision. [Key recovery](#issue-or-recover-an-api-key) uses a reauthorized issuance receipt instead. | Exact after-graph and revision confirm commit; exact before-graph and revision permit only the existing authorized retry. Anything else is unknown, not absent. |

For the disputed issuance row, the API and security owners must [reconcile the conflicting evidence](adr/ADR-contribution-feedback.md#when-evidence-disagrees)
before changing expectations. If they adopt the proposed response, update the handler, signed and MVC cases,
internal contract and public guide together in the restoration change. Keep malformed requests as separate `400` controls.

### Project directories

Here is where the most common code files live in the repository:

```
src/
├── Explore.Domain/                    # Domain Layer
│   ├── *.cs                           # Aggregates (Event.cs, Organization.cs, User.cs)
│   ├── Enums/                         # Status, type, and format enums
│   ├── Interfaces/                    # Marker interfaces (ITenantEntity, IAuditableEntity, ISoftDeletable)
│   └── OutboxMessage.cs               # Transactional outbox entity
│
├── Explore.Application/               # Application Layer
│   ├── DTOs/                          # Data Transfer Objects (e.g., DTOs/Event/CreateEventDto.cs)
│   │   └── <Entity>/Validators/       # DTO Validators (e.g., CreateEventDtoValidator.cs)
│   ├── Features/                      # CQRS Slices grouped by aggregate (Commands/Queries/Handlers)
│   │   └── Events/                    # e.g., Requests/Commands/CreateEventCommand.cs, Handlers/...
│   └── Contracts/                     # Interfaces (Persistence, Infrastructure, Outbox)
│
├── Explore.Persistence/               # Persistence Layer
│   ├── ExploreDbContext.cs            # DbContext (split into .DbSets.cs, .QueryFilters.cs, .SaveChanges.cs)
│   ├── Configurations/                # EF Core entity type configurations
│   └── Repositories/                  # Concrete repository implementations
│
├── Explore.Infrastructure/            # Infrastructure Layer
│   ├── Email/                         # SMTP & Mailpit email dispatcher
│   ├── Storage/                       # S3 / MinIO / Local storage service
│   └── Webhooks/                      # Svix & local webhook dispatchers
│
├── Explore.API/                       # API Host (Composition Root)
│   ├── Controllers/                   # REST API Controllers (EventsController.cs, etc.)
│   ├── Middleware/                    # Tenant resolution, HATEOAS, rate limiting, exception handling
│   ├── Hateoas/                       # Resource assemblers and HAL link builders
│   └── Program.cs                     # API startup & middleware pipeline configuration
│
├── Explore.Blazor/                    # Blazor Server Host (BFF)
│   ├── Endpoints/                     # Auth login/logout and session management
│   ├── Program.cs                     # YARP proxy and OIDC configuration
│   └── App.razor                      # Host HTML shell
│
└── Explore.Blazor.Client/             # Interactive UI Client (Blazor WebAssembly)
    ├── Pages/                         # Routable pages (Events/EventList.razor, EventDetail.razor)
    ├── Components/                    # Reusable UI components & dialogs
    └── Services/                      # Typed API client wrappers & UI state managers
```

---

## 5. Next Steps

- **Want to understand how components interact?** Continue to [ARCHITECTURE_OVERVIEW.md](ARCHITECTURE_OVERVIEW.md).
- **Tracing a write?** Start with [event publication](#create-or-publish-an-event) or [key recovery](#issue-or-recover-an-api-key).
- **Ready to write code?** Follow the recipes in [CONTRIBUTOR_RECIPES.md](CONTRIBUTOR_RECIPES.md).
- **Need local setup instructions?** See [GETTING_STARTED.md](GETTING_STARTED.md).
- **Changing configuration portability?** Follow
  [CONFIGURATION_MANIFEST.md](CONFIGURATION_MANIFEST.md#contributor-guide). The
  closed registry, schema generator, OpenAPI inventory, and generated NSwag
  client must move together; do not hand-edit generated contracts or add a
  compatibility reader for v1alpha1.
