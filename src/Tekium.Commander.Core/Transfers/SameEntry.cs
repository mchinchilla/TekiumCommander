namespace Tekium.Commander.Core.Transfers;

/// <summary>Both paths are the same file: overwriting would destroy it. Refused whatever the user chose for all.</summary>
public readonly record struct SameEntry;
