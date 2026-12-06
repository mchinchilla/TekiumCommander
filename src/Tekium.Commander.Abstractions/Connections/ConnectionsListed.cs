namespace Tekium.Commander.Abstractions.Connections;

/// <summary>
/// The servers, in the source's order. The host copies them into its own list at once: a list type the module's
/// compiler made up must not keep the module loaded (docs/adr/0051 §5).
/// </summary>
public sealed record ConnectionsListed(IReadOnlyList<OfferedConnection> Connections);
