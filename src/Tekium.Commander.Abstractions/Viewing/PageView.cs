namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>The file is shown as pages the plugin draws (docs/adr/0037).</summary>
/// <param name="Document">The pages; the receiver disposes it.</param>
public readonly record struct PageView(IPageDocument Document);
