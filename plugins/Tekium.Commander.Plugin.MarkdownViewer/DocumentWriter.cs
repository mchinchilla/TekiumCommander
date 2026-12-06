using System.Globalization;
using System.Text;
using Markdig.Extensions.Alerts;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Helpers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Tekium.Commander.Abstractions.Viewing;
using MarkdigTable = Markdig.Extensions.Tables.Table;

namespace Tekium.Commander.Plugin.MarkdownViewer;

/// <summary>
/// Turns Markdig's syntax tree into the blocks the app lays out (docs/adr/0051). A block or inline it does not know is
/// shown as written, never dropped. Block nesting is bounded by Markdig; inlines are walked with a stack, since
/// emphasis can nest tens of thousands deep and a stack overflow cannot be caught.
/// </summary>
internal sealed class DocumentWriter(string text, IReadOnlyDictionary<string, DocumentImage> pictures)
{
    /// <summary>As in the Word viewer: more than this is more than a viewer shows (docs/adr/0038 §3).</summary>
    private const int MaxBlocks = 1_000_000;

    /// <summary>Deeper than this, a block is shown as its source text. Markdig refuses far less than a stack's worth.</summary>
    private const int MaxDepth = 64;

    /// <summary>
    /// A long code block in parts, each a framed block of its own: the app's virtualized list builds one part at a time.
    /// Rows of one table would not do: the app builds 20 rows together, 2000 lines (480 ms to show a 10 000-line block).
    /// </summary>
    private const int CodeLinesPerPart = 100;

    /// <summary>Quotes and rules, as GitHub greys them.</summary>
    private const uint Muted = 0x59636E;

    private const string QuoteBar = "\u258E";

    private static readonly string[] Bullets = ["\u2022", "\u25E6", "\u25AA"];

    private readonly HashSet<TaskList> _markers = [];
    private int _count;

    /// <summary>The marker the next paragraph starts with: the first of a list item's.</summary>
    private string? _pendingMarker;

    public bool TooLarge => _count > MaxBlocks;

    public List<DocumentBlock> Write(MarkdownDocument document)
    {
        var blocks = new List<DocumentBlock>();
        Blocks(document, blocks, ParagraphStyle.Body, 0);
        return blocks;
    }

    /// <summary>The whole text as written, framed in parts like a code block: for a document Markdig refuses.</summary>
    public static List<DocumentBlock> AsSource(string text)
    {
        var blocks = new List<DocumentBlock>();
        var part = new StringBuilder();
        int lines = 0;
        foreach (ReadOnlySpan<char> line in text.AsSpan().EnumerateLines())
        {
            if (lines > 0 && lines % CodeLinesPerPart == 0)
            {
                blocks.Add(CodePart(part));
                part.Clear();
            }
            else if (lines > 0)
            {
                part.Append('\n');
            }

            part.Append(line);
            lines++;
        }

        blocks.Add(CodePart(part));
        return blocks;
    }

    private void Blocks(ContainerBlock container, List<DocumentBlock> into, ParagraphStyle style, int depth)
    {
        foreach (Block block in container)
        {
            if (TooLarge)
            {
                return;
            }

            WriteBlock(block, into, style, depth);
        }
    }

    private void WriteBlock(Block block, List<DocumentBlock> into, ParagraphStyle style, int depth)
    {
        if (depth > MaxDepth)
        {
            Plain(block, into, style);
            return;
        }

        switch (block)
        {
            case HeadingBlock heading:
                Paragraph(heading.Inline, into, style with { Heading = heading.Level, Style = style.Style | RunStyle.Bold });
                break;
            case ParagraphBlock paragraph:
                Paragraph(paragraph.Inline, into, style);
                break;
            case CodeBlock code:   // fenced, indented, and front matter
                Code(code, into);
                break;
            case HtmlBlock html:
                Html(html, into, style);
                break;
            case ThematicBreakBlock:
                Add(into, new DocumentParagraph(new[] { new DocumentRun("\u2E3B", RunStyle.None, 0, Muted) }, ParagraphAlignment.Center));
                break;
            case ListBlock list:
                List(list, into, style, depth);
                break;
            case MarkdigTable table:
                Table(table, into, depth);
                break;
            case AlertBlock alert:
                Quote(alert, alert.Kind.ToString(), into, style, depth);
                break;
            case QuoteBlock quote:
                Quote(quote, null, into, style, depth);
                break;
            case LinkReferenceDefinitionGroup or LinkReferenceDefinition or BlankLineBlock:
                break;
            case ContainerBlock container:
                Blocks(container, into, style, depth + 1);
                break;
            default:
                Plain(block, into, style);
                break;
        }
    }

    private void Paragraph(ContainerInline? root, List<DocumentBlock> into, ParagraphStyle style)
    {
        var runs = new RunList(style.Color);
        var pending = new Stack<(Inline Inline, RunStyle Style, string? Link)>();
        if (root is not null)
        {
            PushChildren(pending, root, style.Style, null);
        }

        while (pending.TryPop(out (Inline Inline, RunStyle Style, string? Link) item))
        {
            (Inline inline, RunStyle runStyle, string? link) = item;
            switch (inline)
            {
                case LiteralInline literal:
                    runs.Append(literal.Content.AsSpan(), runStyle, link);
                    break;
                case CodeInline code:
                    runs.Append(code.Content, runStyle | RunStyle.Monospace, link);
                    break;
                case LineBreakInline lineBreak:
                    runs.Append(lineBreak.IsHard ? "\n" : " ", runStyle, link);
                    break;
                case HtmlEntityInline entity:
                    runs.Append(entity.Transcoded.AsSpan(), runStyle, link);
                    break;
                case AutolinkInline autolink:
                    runs.Append(autolink.Url, runStyle, autolink.IsEmail ? "mailto:" + autolink.Url : autolink.Url);
                    break;
                case HtmlInline html:
                    if (IsLineBreak(html.Tag))
                    {
                        runs.Append("\n", runStyle, link);
                    }

                    break;
                case TaskList task:
                    if (!_markers.Contains(task))
                    {
                        runs.Append(task.Checked ? "\u2611 " : "\u2610 ", runStyle, link);
                    }

                    break;
                case LinkInline { IsImage: true } image:
                    if (image.Url is { } url && pictures.TryGetValue(url, out DocumentImage? picture))
                    {
                        Flush(runs, into, style);
                        Add(into, picture);
                    }
                    else
                    {
                        PushChildren(pending, image, runStyle, link);   // its description, for a picture not shown
                    }

                    break;
                case LinkInline anchor:
                    PushChildren(pending, anchor, runStyle, anchor.Url ?? link);
                    break;
                case EmphasisInline emphasis:
                    PushChildren(pending, emphasis, runStyle | Emphasis(emphasis), link);
                    break;
                case ContainerInline container:
                    PushChildren(pending, container, runStyle, link);
                    break;
                default:
                    runs.Append(Source(inline.Span), runStyle, link);   // one the viewer does not know: as written
                    break;
            }
        }

        Flush(runs, into, style);
    }

    private static void PushChildren(Stack<(Inline, RunStyle, string?)> pending, ContainerInline container, RunStyle style, string? link)
    {
        // Pushed last to first, so they pop in order.
        Inline? child = container.LastChild;
        while (child is not null)
        {
            pending.Push((child, style, link));
            child = child.PreviousSibling;
        }
    }

    private static RunStyle Emphasis(EmphasisInline emphasis) =>
        emphasis.DelimiterChar == '~' ? RunStyle.Strikethrough
        : emphasis.DelimiterCount >= 2 ? RunStyle.Bold
        : RunStyle.Italic;

    private static bool IsLineBreak(string? tag) =>
        tag is not null && (tag.StartsWith("<br>", StringComparison.OrdinalIgnoreCase)
            || tag.StartsWith("<br/", StringComparison.OrdinalIgnoreCase)
            || tag.StartsWith("<br ", StringComparison.OrdinalIgnoreCase));

    private void Flush(RunList runs, List<DocumentBlock> into, ParagraphStyle style)
    {
        if (runs.IsEmpty)
        {
            return;
        }

        DocumentRun[] taken = runs.Take();
        string? marker = _pendingMarker ?? (style.Quote ? QuoteBar : style.Nested ? string.Empty : null);
        _pendingMarker = null;
        Add(into, new DocumentParagraph(taken, style.Alignment)
        {
            HeadingLevel = style.Heading,
            ListMarker = marker,
            ListLevel = style.Level,
            RightToLeft = TextDirection.IsRightToLeft(taken),
        });
    }

    private void List(ListBlock list, List<DocumentBlock> into, ParagraphStyle style, int depth)
    {
        int level = style.Inner;
        int number = list.IsOrdered && int.TryParse(list.OrderedStart, NumberStyles.None, CultureInfo.InvariantCulture, out int start) ? start : 1;
        ParagraphStyle inner = style with { Heading = 0, Level = level, Nested = true, Quote = false };
        foreach (Block child in list)
        {
            if (child is not ListItemBlock item)
            {
                WriteBlock(child, into, inner, depth + 1);
                continue;
            }

            string marker = list.IsOrdered
                ? string.Create(CultureInfo.InvariantCulture, $"{number++}{list.OrderedDelimiter}")
                : Bullets[level % Bullets.Length];
            if (item.Count > 0 && item[0] is ParagraphBlock { Inline.FirstChild: TaskList task })
            {
                _markers.Add(task);
                marker = task.Checked ? "\u2611" : "\u2610";
            }

            _pendingMarker = marker;
            Blocks(item, into, inner, depth + 1);
            _pendingMarker = null;
        }
    }

    private void Quote(QuoteBlock quote, string? kind, List<DocumentBlock> into, ParagraphStyle style, int depth)
    {
        ParagraphStyle inner = style with { Heading = 0, Level = style.Inner, Nested = true, Quote = true, Color = Muted };
        if (!string.IsNullOrEmpty(kind))
        {
            // An alert (> [!NOTE]) names its kind as the document wrote it: words of the document, not of the app.
            var label = new RunList(inner.Color);
            label.Append(kind, RunStyle.Bold, null);
            Flush(label, into, inner);
        }

        Blocks(quote, into, inner, depth + 1);
    }

    private void Code(CodeBlock code, List<DocumentBlock> into)
    {
        _pendingMarker = null;
        var part = new StringBuilder();
        StringLine[] lines = code.Lines.Lines ?? [];
        int count = code.Lines.Count;
        for (int i = 0; i < count; i++)
        {
            if (i > 0 && i % CodeLinesPerPart == 0)
            {
                Add(into, CodePart(part));
                part.Clear();
            }
            else if (i > 0)
            {
                part.Append('\n');
            }

            part.Append(lines[i].Slice.AsSpan());
        }

        Add(into, CodePart(part));
    }

    /// <summary>
    /// Arrays, never a collection expression: given to an <see cref="IReadOnlyList{T}"/> the compiler makes a list type
    /// of its own in this assembly, and one instance in the app keeps the plugin's context from being collected.
    /// </summary>
    private static DocumentTable CodePart(StringBuilder part)
    {
        var paragraph = new DocumentParagraph(new[] { new DocumentRun(part.ToString(), RunStyle.Monospace, 0, null) }, ParagraphAlignment.Start) { SpaceAfter = 0 };
        var row = new DocumentTableRow(new[] { new DocumentTableCell(new DocumentBlock[] { paragraph }, 1) });
        return new DocumentTable(Array.Empty<double>(), new[] { row }) { Borders = true };
    }

    private void Html(HtmlBlock html, List<DocumentBlock> into, ParagraphStyle style)
    {
        if (html.Type == HtmlBlockType.Comment)
        {
            return;
        }

        string source = html.Lines.ToString();
        (int heading, bool centered) = HtmlText.Shape(source);
        ParagraphStyle shaped = style with
        {
            Heading = heading > 0 ? heading : style.Heading,
            Style = heading > 0 ? style.Style | RunStyle.Bold : style.Style,
            Alignment = centered ? ParagraphAlignment.Center : style.Alignment,
        };
        var runs = new RunList(shaped.Color);
        runs.Append(HtmlText.Strip(source), shaped.Style, null);
        Flush(runs, into, shaped);
    }

    private void Table(MarkdigTable table, List<DocumentBlock> into, int depth)
    {
        _pendingMarker = null;
        var rows = new List<DocumentTableRow>();
        foreach (Block block in table)
        {
            if (block is not TableRow row)
            {
                continue;
            }

            var cells = new List<DocumentTableCell>();
            int column = 0;
            foreach (Block inner in row)
            {
                if (inner is not TableCell cell)
                {
                    continue;
                }

                int index = cell.ColumnIndex >= 0 ? cell.ColumnIndex : column;
                ParagraphAlignment alignment = index < table.ColumnDefinitions.Count ? Alignment(table.ColumnDefinitions[index].Alignment) : ParagraphAlignment.Start;
                var content = new List<DocumentBlock>();
                Blocks(cell, content, ParagraphStyle.Body with { Alignment = alignment, Style = row.IsHeader ? RunStyle.Bold : RunStyle.None }, depth + 1);
                int span = Math.Max(1, cell.ColumnSpan);
                cells.Add(new DocumentTableCell(content, span));
                column += span;
            }

            rows.Add(new DocumentTableRow(cells));
        }

        Add(into, new DocumentTable([], rows) { Borders = true });
    }

    private static ParagraphAlignment Alignment(TableColumnAlign? align) => align switch
    {
        TableColumnAlign.Center => ParagraphAlignment.Center,
        TableColumnAlign.Right => ParagraphAlignment.End,
        _ => ParagraphAlignment.Start,
    };

    /// <summary>A block shown as it is written in the file.</summary>
    private void Plain(Block block, List<DocumentBlock> into, ParagraphStyle style)
    {
        var runs = new RunList(style.Color);
        runs.Append(Source(block.Span), style.Style, null);
        Flush(runs, into, style);
    }

    private ReadOnlySpan<char> Source(SourceSpan span) =>
        span.Start >= 0 && span.Length > 0 && span.End < text.Length ? text.AsSpan(span.Start, span.Length) : [];

    private void Add(List<DocumentBlock> into, DocumentBlock block)
    {
        into.Add(block);
        _count++;
    }
}
