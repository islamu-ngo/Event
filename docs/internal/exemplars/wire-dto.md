# Exemplar: Wire DTOs

> **Audience:** Contributors | AI agents
> **Status:** Implemented
> **Owner:** platform-api
> **Last Verified:** 2026-12-05
> **Source Anchors:** `docs/internal/RECORD_CONTRACTS.md`, `src/Event.Wire.Contracts/`, `src/Explore.Application/DTOs/`

Upholds `INV-WIRE-001`, `INV-WIRE-002`, `INV-READ-002`, `INV-OAS-001`. Rule:
[`wire-contracts.md`](../../../.agents/rules/wire-contracts.md).

```csharp
namespace Explore.Application.DTOs.Events;

/// <summary>A published event session. Nominal record: named, required, init-only members.</summary>
public sealed record EventSessionDto
{
    public required Guid Id { get; init; }                    // aggregate id: UUIDv7 Guid
    public required string Title { get; init; }
    public required DateTimeOffset StartsAt { get; init; }
    public required DateTimeOffset EndsAt { get; init; }
    public required int SessionTypeId { get; init; }          // lookup: Id, Code and Name, never the enum wrapper
    public required string SessionTypeCode { get; init; }
    public required string SessionTypeName { get; init; }
    public string? Room { get; init; }                         // optional members default to null
}

/// <summary>Request body for renaming a session. Small, explicit, and mapped to a command in one place.</summary>
public sealed record RenameEventSessionRequest
{
    public required string Name { get; init; }

    public RenameEventSessionCommand ToCommand(Guid eventId, Guid sessionId, Guid actorId) =>
        new() { EventId = eventId, SessionId = sessionId, Name = Name, ActorId = actorId };
}
```

## Shape rules

| Correct | Wrong | Invariant |
|---|---|---|
| Nominal `required`/`init` records | `record EventSessionDto(Guid Id, string Title, DateTimeOffset StartsAt, DateTimeOffset EndsAt, int TypeId, string? Room)` | `INV-READ-002` |
| `*Id`, `*Code`, `*Name` for lookups | Exposing the persisted enum wrapper | `INV-WIRE-002` |
| A named resource, or `204` | `BaseCommandResponse<Guid>`, a bare `bool`, a bare array | `INV-WIRE-001` |
| camelCase on the wire (serializer default) | PascalCase JSON or query names | `INV-WIRE-002` |
| Identity from the principal (`actorId` argument) | An `ActorId` property clients can set | `INV-AUTH-002` |

## Regeneration

A wire change regenerates the OpenAPI document and the generated client in the same commit (`INV-OAS-001`):

```bash
dotnet msbuild src/Explore.Blazor.Client/Explore.Blazor.Client.csproj -target:GenerateApiClient -property:Configuration=Release
dotnet test --project tests/Explore.GeneratedContracts.Tests/Explore.GeneratedContracts.Tests.csproj --configuration Release
```
