namespace Tekium.Commander.Core.Paths;

/// <summary>The typed address is refused before going anywhere.</summary>
internal readonly record struct AddressRejected(AddressProblem Problem);
