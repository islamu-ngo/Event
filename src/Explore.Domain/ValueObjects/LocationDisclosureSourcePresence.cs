namespace Explore.Domain.ValueObjects;

/// <summary>Source shape retained when an exact value cannot leave the public storage reader.</summary>
public readonly record struct LocationDisclosureSourcePresence
{
    public required bool OwnerPresent { get; init; }
    public required bool OwnerNonempty { get; init; }
    public required bool PiiPresent { get; init; }
    public required bool AddressPresent { get; init; }
    public required bool PostcodePresent { get; init; }
}
