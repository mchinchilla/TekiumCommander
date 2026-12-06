using Tekium.Commander.Abstractions.Connections;

namespace Tekium.Commander.App.Tests;

/// <summary>A source of servers that answers what it was given (docs/adr/0052).</summary>
internal sealed class FixedConnectionSource(string origin, ConnectionListResult answer) : IConnectionSource
{
    public string Origin => origin;

    public ValueTask<ConnectionListResult> ListAsync(CancellationToken cancellationToken) => ValueTask.FromResult(answer);
}
