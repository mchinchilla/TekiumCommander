namespace Tekium.Commander.Core.Connections;

/// <summary>Why the form is not a location yet (docs/adr/0052); the window says it in words.</summary>
internal enum ConnectionProblem
{
    NoHost = 0,
    BadHost = 1,
    BadPort = 2,
    BadUser = 3,
    UnknownScheme = 4,
}
