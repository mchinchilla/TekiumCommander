using Tekium.Commander.Core.Paths;

namespace Tekium.Commander.Core.Tests.Paths;

/// <summary>No remote scheme registered: typed addresses resolve against the disk and the archives only.</summary>
internal sealed class NoRemoteSchemes : IRemoteSchemes
{
    public bool TryGetDefaultPort(string scheme, out int port)
    {
        port = 0;
        return false;
    }
}
