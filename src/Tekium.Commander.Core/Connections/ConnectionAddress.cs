using System.Globalization;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Paths;

namespace Tekium.Commander.Core.Connections;

/// <summary>
/// The connections window's fields to a location and back (docs/adr/0052). The rules are a typed address's
/// (docs/adr/0022): <see cref="VfsAuthority.TryCreate"/> checks the server, an empty user is the local one, an empty
/// port the scheme's.
/// </summary>
internal static class ConnectionAddress
{
    public static ConnectionAddressResult Build(ConnectionFields fields, string defaultUser, IRemoteSchemes schemes)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(schemes);
        if (!schemes.TryGetDefaultPort(fields.Scheme, out int port))
        {
            return new ConnectionInvalid(ConnectionProblem.UnknownScheme);
        }

        string host = fields.Host.Trim();
        if (host.Length > 1 && host[0] == '[' && host[^1] == ']')
        {
            host = host[1..^1];
        }

        if (host.Length == 0)
        {
            return new ConnectionInvalid(ConnectionProblem.NoHost);
        }

        string portText = fields.Port.Trim();
        if (portText.Length > 0
            && (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out port) || port is < 1 or > 65535))
        {
            return new ConnectionInvalid(ConnectionProblem.BadPort);
        }

        string user = fields.User.Trim();
        if (user.Length == 0)
        {
            user = defaultUser;
        }
        else if (user.AsSpan().IndexOfAny(':', '/') >= 0)
        {
            return new ConnectionInvalid(ConnectionProblem.BadUser);
        }

        if (!VfsAuthority.TryCreate(user, host, port, out VfsAuthority? authority))
        {
            // The user was checked above; what is left to refuse is the host.
            return new ConnectionInvalid(VfsAuthority.TryCreate(user, "h", port, out _) ? ConnectionProblem.BadHost : ConnectionProblem.BadUser);
        }

        string folder = fields.Folder.Trim();
        string path = folder.Length == 0 ? "/" : folder[0] == '/' ? folder : "/" + folder;
        return new ConnectionBuilt(new VfsPath(fields.Scheme, path) { Authority = authority });
    }

    /// <summary>The fields that build <paramref name="location"/> again, to edit a saved connection.</summary>
    public static ConnectionFields FieldsOf(VfsPath location)
    {
        VfsAuthority? authority = location.Authority;
        return new ConnectionFields(
            location.Scheme,
            authority?.Host ?? string.Empty,
            authority?.Port.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            authority?.User ?? string.Empty,
            location.Path);
    }
}
