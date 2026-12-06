using Markdig.Syntax;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.MarkdownViewer;

/// <summary>
/// Shows a Markdown file as formatted text (docs/adr/0051): headings, emphasis, lists, quotes, code, tables, links and
/// the pictures it holds from beside it. Hands the app the <see cref="RichDocument"/> the Word viewer does, so the app
/// lays it out with no change; nothing of the plugin stays behind once it is open.
/// </summary>
internal sealed class MarkdownFileViewer : IFileViewer
{
    /// <summary>As the footer shows it: an identifier, never translated.</summary>
    internal const string FormatName = "Markdown";

    /// <summary>
    /// The largest file shown formatted. Parsing a crafted document (lists indented one step deeper on every line) grows
    /// with the square of its size: 1 MB takes a second, 2 MB three. A larger file goes to the text viewer instead.
    /// </summary>
    internal const long MaxBytes = 4 * 1024 * 1024;

    /// <summary>Above the text viewer's 60 for a name it knows (docs/adr/0035 §3), below a format's signature.</summary>
    internal const int Confidence = 70;

    public ViewerMatch Match(ViewerProbe probe) =>
        HasMarkdownName(probe.FileName) && probe.Length <= MaxBytes && MarkdownText.LooksLikeText(probe.Head.Span)
            ? new Matched(Confidence)
            : new NoMatch();

    internal static bool HasMarkdownName(string fileName)
    {
        ReadOnlySpan<char> extension = Path.GetExtension(fileName.AsSpan());
        return extension.Equals(".md", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".markdown", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".mdown", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".mkd", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".mkdn", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".mdwn", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".mdtxt", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".mdtext", StringComparison.OrdinalIgnoreCase);
    }

    public async ValueTask<OpenViewResult> OpenAsync(ViewerSource source, CancellationToken cancellationToken)
    {
        if (source.Probe.Length > MaxBytes)
        {
            return new Unreadable(source.Path, UnreadableReason.Unsupported);
        }

        (byte[]? content, OpenViewResult notRead) = await FileBytes.ReadAsync(source.Provider, source.Path, MaxBytes, cancellationToken).ConfigureAwait(false);
        if (content is null)
        {
            return notRead;
        }

        string text = MarkdownText.Decode(content);
        if (!MarkdownReading.TryParse(text, out MarkdownDocument? document))
        {
            // Nested deeper than Markdig reads: the file opened as text before this viewer, so it still shows, as written.
            return new RichTextView(new RichDocument(FormatName, source.Probe.Length, DocumentWriter.AsSource(text)));
        }

        Dictionary<string, DocumentImage> pictures = await LocalPictures.LoadAsync(source, document, cancellationToken).ConfigureAwait(false);
        if (cancellationToken.IsCancellationRequested)
        {
            return new Cancelled();
        }

        var writer = new DocumentWriter(text, pictures);
        List<DocumentBlock> blocks = writer.Write(document);
        return writer.TooLarge
            ? new Unreadable(source.Path, UnreadableReason.Unsupported)   // more than a viewer shows
            : new RichTextView(new RichDocument(FormatName, source.Probe.Length, blocks));
    }
}
