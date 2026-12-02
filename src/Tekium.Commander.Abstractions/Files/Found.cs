namespace Tekium.Commander.Abstractions.Files;

/// <summary>The entry exists.</summary>
/// <param name="Entry">What it is, links not followed.</param>
public readonly record struct Found(EntrySnapshot Entry);
