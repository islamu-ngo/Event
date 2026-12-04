---
name: blazor-server
description: Apply when editing Explore.Blazor server-side BFF, auth, proxy, or SSR code.
paths:
  - "src/Explore.Blazor/**/*.cs"
  - "src/Explore.Blazor/**/*.razor"
related_skills: [blazor-bff-patterns, auth-patterns]
related_docs: [docs/internal/BLAZOR.md, docs/internal/SECURITY-MODEL.md, docs/internal/ARCHITECTURE.md]
minimum_tests: [Explore.Blazor.IntegrationTests, Event.Architecture.Tests]
related_intents: [bff-auth-bug]
doc_type: procedure
owner: platform-web
last_verified: 2026-12-04
gates: [BlazorIsolationArchitectureTests, EventWebBffHostingArchitectureTests]
invariant_ids: [INV-LAYER-004, INV-ROUTE-002, INV-SECRET-001]
---

<!-- GENERATED from .agents/rules/blazor-server.md by: dotnet run eng/tools/render-governance.cs — do not edit. -->

# Blazor Server / BFF Rules

## Applies To
- `src/Explore.Blazor/**/*.cs`, `src/Explore.Blazor/**/*.razor`

## Path-Specific Constraints
- **BFF Boundary**: Tokens must stay server-side. Use YARP to proxy `/api/*` requests. Never expose raw bearer tokens to the client.
- **Concern Separation**: Use dedicated forwarding handlers/transforms for tokens, tenants, and setup-secrets.
- **Pooled Clients**: Keep `UseCookies = false` on outbound server-side API clients.
- **SSR Safety**: Avoid component logic that assumes `HttpContext` presence (crucial for InteractiveAuto components).
- **Endpoint Modularization**: Organize auth, setup, preference, storage, support-access, and ATProto endpoints into dedicated extension files.
- **Dynamic Schemes & OAuth**: Manage OIDC/OAuth schemes via `IDynamicAuthSchemeManager`. Expose AT Protocol client metadata (`/oauth/client-metadata.json`) and JWKS (`/oauth/jwks.json`) via `AtprotoOAuthEndpointExtensions`.

## Must Read
- [Multi-tenancy reference](../../docs/internal/OPERATIONS_REFERENCE.md#4-multi-tenancy-inv-tenant-001)
- [docs/internal/BLAZOR.md](../../docs/internal/BLAZOR.md)
- [docs/internal/SECURITY-MODEL.md](../../docs/internal/SECURITY-MODEL.md)

## Verification
- Build: `dotnet build --configuration Release --verbosity quiet`
- Tests: `Explore.Blazor.IntegrationTests`, `Event.Architecture.Tests`

## Related
- Intents: `bff-auth-bug`
- Agents: `backend-engineer-agent.md`, `presentation-engineer-agent.md`, `quality-verifier-agent.md`
- Rules: `blazor-client.md`, `api-controllers.md`
