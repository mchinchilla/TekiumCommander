using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.Abstractions;

/// <summary>
/// Who and where on a remote file system: <c>user@host:port</c>, always complete and normalized, so two spellings of
/// one server compare equal (docs/adr/0022). Never holds a password.
/// </summary>
public sealed record VfsAuthority
{
    private VfsAuthority(string user, string host, int port)
    {
        User = user;
        Host = host;
        Port = port;
    }

    /// <summary>The account on the server, as typed: user names can be case-sensitive.</summary>
    public string User { get; }

    /// <summary>Host name in lowercase, or an IP address; an IPv6 address without brackets.</summary>
    public string Host { get; }

    /// <summary>TCP port, 1 to 65535.</summary>
    public int Port { get; }

    /// <summary>The single place where an authority is validated and normalized.</summary>
    /// <param name="user">
    /// Account name: not empty, no control characters, <c>:</c> (a password would follow) or <c>/</c>. It may hold
    /// <c>@</c> (<c>user@domain</c> accounts): the host follows the last one.
    /// </param>
    /// <param name="host">Host name or address: not empty, no spaces, control characters, <c>/</c>, <c>@</c> or brackets.</param>
    /// <param name="port">1 to 65535.</param>
    /// <param name="authority">The authority, host in lowercase.</param>
    /// <returns>Whether the parts are valid.</returns>
    [SuppressMessage(
        "Globalization",
        "CA1308:Normalize strings to uppercase",
        Justification = "Host names are case-insensitive and shown in lowercase by convention (RFC 4343); the result is a canonical form for comparison and display, never round-tripped back to the original case.")]
    public static bool TryCreate(string? user, string? host, int port, [NotNullWhen(true)] out VfsAuthority? authority)
    {
        authority = null;
        if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(host) || port is < 1 or > 65535)
        {
            return false;
        }

        foreach (char c in user)
        {
            if (char.IsControl(c) || c is ':' or '/')
            {
                return false;
            }
        }

        foreach (char c in host)
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c) || c is '@' or '/' or '\\' or '[' or ']')
            {
                return false;
            }
        }

        authority = new VfsAuthority(user, host.ToLowerInvariant(), port);
        return true;
    }

    /// <summary><c>user@host:port</c>, with an IPv6 address in brackets.</summary>
    /// <returns>The authority as shown and typed.</returns>
    public override string ToString() =>
        Host.Contains(':', StringComparison.Ordinal)
            ? string.Concat(User, "@[", Host, "]:", Port.ToString(System.Globalization.CultureInfo.InvariantCulture))
            : string.Concat(User, "@", Host, ":", Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
