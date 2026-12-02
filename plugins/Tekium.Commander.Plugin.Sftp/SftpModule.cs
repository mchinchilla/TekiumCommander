using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Plugin.Sftp;

/// <summary>
/// Remote folders over SFTP (docs/adr/0021, 0022). Registering touches no SSH.NET type: nothing of the library loads
/// until the first connection.
/// </summary>
public sealed class SftpModule : ITekiumModule
{
    /// <summary>The scheme of SFTP locations.</summary>
    public const string SchemeName = "sftp";

    /// <summary>SSH's port when none is typed.</summary>
    public const int DefaultPort = 22;

    /// <inheritdoc />
    public string Id => "tekium.sftp";

    /// <inheritdoc />
    public void Register(IModuleRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddRemoteScheme(new RemoteScheme(SchemeName, DefaultPort));
    }
}
