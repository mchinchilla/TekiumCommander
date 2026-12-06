namespace Tekium.Commander.Abstractions.Connections;

/// <summary>A server a module offers (docs/adr/0052): its name there and where it opens.</summary>
/// <param name="Name">The name in the source, such as a <c>Host</c> alias.</param>
/// <param name="Location">A location with a server (<see cref="VfsPath.Authority"/>), on a scheme the module registered as remote.</param>
public sealed record OfferedConnection(string Name, VfsPath Location);
