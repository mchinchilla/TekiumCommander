namespace Tekium.Commander.Core.Paths;

/// <summary>The schemes registered as remote file systems, with the port used when none is typed (docs/adr/0022).</summary>
internal interface IRemoteSchemes
{
    /// <param name="scheme">Scheme, case-insensitive.</param>
    /// <param name="port">Its default port when it is remote.</param>
    /// <returns>Whether <paramref name="scheme"/> is a remote file system.</returns>
    bool TryGetDefaultPort(string scheme, out int port);
}
