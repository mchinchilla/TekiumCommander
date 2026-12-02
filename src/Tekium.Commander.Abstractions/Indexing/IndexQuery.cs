namespace Tekium.Commander.Abstractions.Indexing;

/// <summary>A name search.</summary>
/// <param name="Pattern">Substring (<c>informe</c>) or glob (<c>*.cs</c>).</param>
public readonly record struct IndexQuery(string Pattern);
