# Exemplar: Architecture and Governance Tests

> **Audience:** Contributors | AI agents
> **Status:** Implemented
> **Owner:** maintainers
> **Last Verified:** 2026-12-05
> **Source Anchors:** `tests/Event.Architecture.Tests/TemporariesGovernanceTests.cs`, `tests/Event.Architecture.Tests/EnforcementParityTests.cs`, `tests/Event.Architecture.Tests/GovernanceTestRepository.cs`

Upholds `INV-GOV-002`, `INV-GOV-003`, `INV-TEST-001`. Rule:
[`governance-gates.md`](../../../.agents/rules/governance-gates.md); procedure: the `invariant-authoring` skill.

A gate is a **pure validator** over committed inputs, proven by a positive test on the real repository and by
**negative fixtures** that mutate the input in memory and assert the specific violation.

```csharp
namespace Event.Architecture.Tests;

/// <summary>Proves every widget declares an owner (INV-EXAMPLE-001).</summary>
[Category("Governance")]                         // runs in the required "Governance Gates" step
public sealed class WidgetOwnershipTests
{
    [Test]
    public async Task CommittedWidgetsDeclareAnOwner()
    {
        string[] violations = WidgetOwnership.Validate(Read("eng/enforcement/widgets.json"));
        foreach (string violation in violations)
        {
            Console.Error.WriteLine(violation);   // actionable output in CI logs
        }

        await Assert.That(violations).IsEmpty();
    }

    [Test]
    public async Task MissingOwnerFails()
    {
        JsonNode widgets = JsonNode.Parse(Read("eng/enforcement/widgets.json"))!;
        widgets["widgets"]![0]!.AsObject().Remove("owner");   // mutate the real input, in memory

        await Assert.That(WidgetOwnership.Validate(widgets.ToJsonString()))
            .Contains("widget 'alpha' is missing 'owner'");        // assert the specific message
    }

    private static string Read(string path) => File.ReadAllText(ContextSystemHelpers.RepoPath(path.Split('/')));
}

/// <summary>Pure validator: text in, one actionable message per violation out. No I/O, no clock.</summary>
internal static class WidgetOwnership
{
    public static string[] Validate(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty("widgets").EnumerateArray()
            .Where(widget => !widget.TryGetProperty("owner", out JsonElement owner) || owner.GetString() is not { Length: > 0 })
            .Select(widget => $"widget '{widget.GetProperty("id").GetString()}' is missing 'owner'")
            .ToArray();
    }
}
```

## Rules

| Correct | Wrong | Invariant |
|---|---|---|
| Reflection, endpoint metadata, workflow YAML, JSON manifests | Grepping C# source text in an assertion (counting shapes belongs to the census) | `INV-TEST-001` |
| A negative fixture per failure mode asserting its message | Proving the gate only by its passing case | `INV-GOV-002` |
| Inject "today" for expiry rules | `DateTime.Now` inside the validator | `INV-GOV-004` |
| `[Category("Governance")]` so the required workflow runs it | A test only an optional workflow runs | `INV-GOV-003` |
| A temp-directory `GovernanceTestRepository` for file-writing paths | Mocking the filesystem | `INV-TEST-001` |

After the gate exists, register the invariant as `enforced` with
`"gate": { "kind": "architecture_test", "ref": "WidgetOwnershipTests/CommittedWidgetsDeclareAnOwner" }` and run
`dotnet run eng/tools/render-governance.cs`; `InvariantRegistryTests` proves the reference resolves.
