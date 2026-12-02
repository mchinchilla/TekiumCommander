namespace Tekium.Commander.Core.Paths;

/// <summary>Why a typed address is refused.</summary>
internal enum AddressProblem
{
    /// <summary>Not <c>scheme://[user@]host[:port][/path]</c>: no host, a bad port, an unclosed bracket.</summary>
    Malformed,

    /// <summary><c>user:password@host</c>: a password is never part of a location; it is asked for when needed.</summary>
    PasswordInAddress,

    /// <summary>A server named for a scheme no loaded module serves as remote.</summary>
    UnknownScheme,
}
