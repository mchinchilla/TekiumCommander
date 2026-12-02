namespace Tekium.Commander.Operations;

/// <summary>How an operation ended.</summary>
internal enum OperationEnd
{
    /// <summary>Every entry was handled (done, skipped or failed).</summary>
    Completed,

    /// <summary>Stopped by the user before the end: by cancelling, or by answering "cancel" to a conflict.</summary>
    Cancelled,
}
