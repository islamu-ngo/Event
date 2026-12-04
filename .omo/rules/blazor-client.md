---
name: blazor-client
description: Apply when editing Explore.Blazor.Client components, styles, or UI services.
paths:
  - "src/Explore.Blazor.Client/**/*.cs"
  - "src/Explore.Blazor.Client/**/*.razor"
  - "src/Explore.Blazor.Client/**/*.razor.css"
related_skills: [blazor-ui-conventions, blazor-css-isolation, design-system]
related_docs: [docs/internal/BLAZOR.md, docs/internal/ACCESSIBILITY.md, docs/internal/DESIGN_SYSTEM.md, docs/internal/INVARIANTS.md]
minimum_tests: [Explore.Blazor.Client.Tests, Event.Architecture.Tests]
related_intents: [blazor-component-affordance, add-hal-link]
doc_type: procedure
owner: platform-web
last_verified: 2026-12-04
gates: [BlazorClientArchitectureTests, BlazorIsolationArchitectureTests]
invariant_ids: [INV-HAL-001, INV-LAYER-004]
---

<!-- GENERATED from .agents/rules/blazor-client.md by: dotnet run eng/tools/render-governance.cs — do not edit. -->

# Blazor Client Rules

## Applies To
- `src/Explore.Blazor.Client/**/*.{cs,razor,razor.css}`

## Path-Specific Constraints
- **Component Parameters**: Auto-properties only (`public string Value { get; set; } = string.Empty;`). Never mutate or set component parameters imperatively via `@ref`.
- **Parameter State**: Use `ParameterState<T>` for parameter update flows where applicable to manage reactive state cleanly.
- **Theming & CssBuilder**: Use `CssBuilder`, scoped CSS (`.razor.css`), and theme variables. Hard-coding inline style attributes or colors is strictly forbidden.
- **HAL Affordance Gating**: Client action buttons, menus, and controls are gated strictly by checking the presence of HAL `_links` in received DTOs, never by local role/claim checks.
- **Render Mode**: Default to `InteractiveAuto`. Avoid assumptions about server-only state in shared client components.
- **MudBlazor v9**: Use MudBlazor v9 APIs exclusively. Prefer repo-standard wrapper components over raw MudBlazor controls.
- **CSS Isolation (BEM)**: Every `.razor` file should have a matching `.razor.css`. Use BEM naming for scoped classes.
- **Deep Selectors**: Use `::deep` only as a last resort for third-party component overrides.
- **Accessibility**: Structural semantics (headings, focus, labels) take precedence over visual shortcuts.
- **Record-Owned State**: Follow the [primary record-selection policy](../../docs/internal/GOVERNANCE.md#primary-record-selection-policy). Handwritten immutable snapshots and structurally eligible generated response/value contracts use records. Generated protocol inputs, HAL/inherited/file/exception shapes, and reasoned mutable edit/service state remain classes; the exact generated mutable inventory is owned by `eng/tools/Explore.GeneratedContracts/mutable-generated-contracts.txt`.
- **Generated Client Ownership**: Never hand-edit `Clients/EventApiClient.g.cs`. Use the pinned NSwag plus repository-owned Roslyn target; generated record properties are `init` except `[JsonExtensionData] AdditionalProperties`, which remains settable for System.Text.Json AOT, and generated diagnostic text omits all member values.
- **Published Collections**: Handwritten record state snapshots caller-owned lists, dictionaries, sets, and bytes; expose read-only/immutable members and preserve generated-client, base64 JSON, and component rerender semantics.

## Must Read
- [INVARIANTS.md](../../docs/internal/INVARIANTS.md) (`INV-HAL-001`)
- [docs/internal/BLAZOR.md](../../docs/internal/BLAZOR.md)
- [docs/internal/ACCESSIBILITY.md](../../docs/internal/ACCESSIBILITY.md)

## Verification
- Build: `dotnet build --configuration Release --verbosity quiet`
- Tests: `Explore.Blazor.Client.Tests`, `Event.Architecture.Tests`

## Related
- Intents: `blazor-component-affordance`, `add-hal-link`
- Agents: `presentation-engineer-agent.md`, `quality-verifier-agent.md`
- Rules: `blazor-server.md`, `api-hateoas.md`, `tests.md`
