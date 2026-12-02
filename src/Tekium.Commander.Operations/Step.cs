namespace Tekium.Commander.Operations;

/// <summary>How handling one entry ended, for the walk above it.</summary>
internal enum Step
{
    /// <summary>Handled. For a move, the source can go.</summary>
    Done,

    /// <summary>Skipped or failed, already reported. The walk goes on, but a move keeps the source folder.</summary>
    NotDone,

    /// <summary>The operation is cancelled: unwind without touching anything else.</summary>
    Stop,
}
