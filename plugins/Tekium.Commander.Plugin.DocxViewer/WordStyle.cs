namespace Tekium.Commander.Plugin.DocxViewer;

/// <summary>One style of <c>styles.xml</c>, as written: its own properties, before what it is based on.</summary>
/// <param name="Name">The built-in name ("heading 1"): unlike the id, Word never translates it.</param>
/// <param name="BasedOn">The style it inherits from, if any.</param>
/// <param name="Paragraph">Its paragraph properties.</param>
/// <param name="Run">Its run properties.</param>
internal sealed record WordStyle(string? Name, string? BasedOn, ParagraphProperties Paragraph, RunProperties Run);
