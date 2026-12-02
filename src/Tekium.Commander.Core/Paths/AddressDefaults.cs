namespace Tekium.Commander.Core.Paths;

/// <summary>What fills in a typed address: the account when none is typed, and each remote scheme's port.</summary>
/// <param name="User">The local user's name.</param>
/// <param name="Schemes">The remote schemes loaded now.</param>
internal sealed record AddressDefaults(string User, IRemoteSchemes Schemes);
