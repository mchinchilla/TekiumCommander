using System.Diagnostics.CodeAnalysis;
using Markdig;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Syntax;

namespace Tekium.Commander.Plugin.MarkdownViewer;

/// <summary>
/// Markdig with the extensions the viewer draws, and nothing else (docs/adr/0051): GitHub's tables, strikethrough, task
/// lists, bare links, alerts, and front matter. Built on first use, so loading the plugin never loads Markdig.
/// </summary>
internal static class MarkdownReading
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseEmphasisExtras(EmphasisExtraOptions.Strikethrough)
        .UseTaskLists()
        .UseAutoLinks()
        .UseAlertBlocks()
        .UseYamlFrontMatter()
        .Build();

    /// <summary>False when the document nests deeper than Markdig reads (it refuses rather than overflow the stack).</summary>
    public static bool TryParse(string text, [NotNullWhen(true)] out MarkdownDocument? document)
    {
        try
        {
            document = Markdown.Parse(text, Pipeline);
            return true;
        }
        catch (ArgumentException)
        {
            // Markdig's only way of saying "nested too deep": the boundary with a library that has no other, as the
            // Word viewer's with the zip and XML readers (docs/adr/0038 §3). Nothing else in the parse throws it.
            document = null;
            return false;
        }
    }
}
