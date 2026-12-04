namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>
/// A document as formatted text, reflowed by the app, not laid out in pages (docs/adr/0038 §2). Only contract types,
/// strings and arrays: the plugin's context can be unloaded while the app still shows it.
/// </summary>
/// <param name="FormatName">The format, as the footer shows it ("DOCX"): an identifier, never translated.</param>
/// <param name="Length">The file's length in bytes.</param>
/// <param name="Blocks">The body, in order.</param>
public sealed record RichDocument(string FormatName, long Length, IReadOnlyList<DocumentBlock> Blocks);
