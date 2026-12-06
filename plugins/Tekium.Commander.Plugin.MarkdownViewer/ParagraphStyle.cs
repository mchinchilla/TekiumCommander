using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.MarkdownViewer;

/// <summary>What the blocks around a paragraph make of it: a heading, a list or a quote it sits in, its cell's alignment.</summary>
/// <param name="Heading">1 to 6 in a heading, else 0.</param>
/// <param name="Style">Set on every run: bold in a heading or a table's header.</param>
/// <param name="Color">0xRRGGBB for every run; null for the default.</param>
/// <param name="Alignment">From a table column.</param>
/// <param name="Level">How deep in lists and quotes, 0 the outermost.</param>
/// <param name="Nested">Inside a list or a quote: a paragraph after an item's first shows no marker, but is indented.</param>
/// <param name="Quote">Inside a quote: each paragraph carries its bar.</param>
internal readonly record struct ParagraphStyle(
    int Heading,
    RunStyle Style,
    uint? Color,
    ParagraphAlignment Alignment,
    int Level,
    bool Nested,
    bool Quote)
{
    public static ParagraphStyle Body => default;

    /// <summary>The level of a list or quote opened inside this one.</summary>
    public int Inner => Nested ? Level + 1 : 0;
}
