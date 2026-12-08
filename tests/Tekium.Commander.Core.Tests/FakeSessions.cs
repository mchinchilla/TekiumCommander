using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Connections;

namespace Tekium.Commander.Core.Tests;

/// <summary>Sessions a test opens and closes by hand, recording what it was asked to end.</summary>
internal sealed class FakeSessions(string scheme) : IRemoteSessions
{
    private readonly List<RemoteSession> _open = [];

    public string Scheme { get; } = scheme;

    public IReadOnlyList<RemoteSession> Open => [.. _open];

    public List<VfsAuthority> Disconnected { get; } = [];

    public event EventHandler? Changed;

    /// <summary>Whether anyone listens: the catalog must stop when the module goes.</summary>
    public bool IsWatched => Changed is not null;

    public void Add(RemoteSession session)
    {
        _open.Add(session);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public ValueTask DisconnectAsync(VfsAuthority authority, CancellationToken cancellationToken)
    {
        Disconnected.Add(authority);
        _open.RemoveAll(session => session.Authority == authority);
        Changed?.Invoke(this, EventArgs.Empty);
        return ValueTask.CompletedTask;
    }
}
