namespace Tekium.Commander.Operations;

/// <summary>How an operation ended.</summary>
internal enum OperationEnd
{
    /// <summary>Every entry was handled (done, skipped or failed).</summary>
    Completed,

    /// <summary>Stopped by the user before the end: by cancelling, or by answering "cancel" to a conflict.</summary>
    Cancelled,

    /// <summary>
    /// Stopped at the first entry whose file system went out of reach (<c>Unavailable</c>): every remaining entry would
    /// fail the same way, each after its own timeout (docs/adr/0022).
    /// </summary>
    Interrupted,
}
