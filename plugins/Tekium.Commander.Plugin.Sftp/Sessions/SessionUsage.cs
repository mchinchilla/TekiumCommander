namespace Tekium.Commander.Plugin.Sftp.Sessions;

/// <summary>
/// What is using one connection now (docs/adr/0024 §5): calls and open handles, counted so a connection that must be
/// retired closes only once they end, and the upload budget its uploads share (§6). Changed only under
/// <see cref="SftpSessions"/>' lock.
/// </summary>
internal sealed class SessionUsage(long uploadBudget)
{
    public int Count { get; set; }

    /// <summary>No longer handed out: it closes when <see cref="Count"/> reaches zero.</summary>
    public bool Retiring { get; set; }

    /// <summary>Closing has started, or the connection was dropped.</summary>
    public bool Closing { get; set; }

    public TaskCompletionSource Closed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public UploadBudget Budget { get; } = new(uploadBudget);
}
