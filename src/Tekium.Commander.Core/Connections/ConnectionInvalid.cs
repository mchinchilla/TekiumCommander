namespace Tekium.Commander.Core.Connections;

/// <summary>The form is not a location: the first problem found.</summary>
internal sealed record ConnectionInvalid(ConnectionProblem Problem);
