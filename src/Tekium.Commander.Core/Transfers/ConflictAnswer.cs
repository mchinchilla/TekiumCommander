namespace Tekium.Commander.Core.Transfers;

/// <summary>The user's answer to one conflict.</summary>
/// <param name="Action">What to do.</param>
/// <param name="ForAll">Apply it to every later conflict of the same operation without asking.</param>
public readonly record struct ConflictAnswer(ConflictAction Action, bool ForAll);
