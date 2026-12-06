namespace Tekium.Commander.Abstractions.Connections;

/// <summary>
/// Servers a module knows of, offered in the connections window beside the ones the user saved (docs/adr/0052,
/// contract 0.15): the SFTP plugin's are the hosts of <c>~/.ssh/config</c>. Asked each time the window opens, so an
/// edit to the source shows without a restart; the host copies what it gets and keeps nothing of the module's.
/// </summary>
public interface IConnectionSource
{
    /// <summary>Where the servers come from, as the window heads them: a path such as <c>~/.ssh/config</c>, never translated.</summary>
    string Origin { get; }

    /// <summary>Reads the servers now. Called off the UI thread.</summary>
    /// <param name="cancellationToken">The window closed.</param>
    /// <returns>The servers, in the source's order; none is not an error.</returns>
    ValueTask<ConnectionListResult> ListAsync(CancellationToken cancellationToken);
}
