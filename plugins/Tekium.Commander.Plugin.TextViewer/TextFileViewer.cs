using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.TextViewer;

/// <summary>
/// Shows a file as lines of text when its content reads as text, whatever its name (docs/adr/0035 §4). The name only
/// says how sure it is.
/// </summary>
internal sealed class TextFileViewer : IFileViewer
{
    /// <summary>A byte order mark, or a name of a text format, with content that confirms it.</summary>
    internal const int Confirmed = 60;

    /// <summary>Content that reads as text, under a name that says nothing.</summary>
    internal const int ContentOnly = 20;

    public ViewerMatch Match(ViewerProbe probe) => TextSniffer.Sniff(probe.Head.Span, probe.IsWholeFile) switch
    {
        NotText => new NoMatch(),
        LooksLikeText text => new Matched(text.Format.BomLength > 0 || KnownTextNames.Contains(probe.FileName) ? Confirmed : ContentOnly),
    };

    public async ValueTask<OpenViewResult> OpenAsync(ViewerSource source, CancellationToken cancellationToken)
    {
        if (TextSniffer.Sniff(source.Probe.Head.Span, source.Probe.IsWholeFile).Value is not LooksLikeText text)
        {
            return new Unreadable(source.Path, UnreadableReason.Unsupported);
        }

        OpenReadResult open = await source.Provider.OpenReadAsync(source.Path, cancellationToken).ConfigureAwait(false);
        return open switch
        {
            Opened opened => new TextView(Document(source, opened.Handle, text.Format)),
            NotFound notFound => notFound,
            NotAFile notAFile => notAFile,
            Denied denied => denied,
            Locked locked => locked,
            Unreadable unreadable => unreadable,
            Unavailable unavailable => unavailable,
            Failed failed => failed,
            Cancelled cancelled => cancelled,
        };
    }

    private static TextDocument Document(ViewerSource source, IReadHandle handle, TextFormat format)
    {
        // The handle's length when it knows it: the file may have changed since the probe.
        long length = handle is IRandomAccessReadHandle random ? random.Length : source.Probe.Length;
#pragma warning disable CA2000 // The document owns the reader, and the receiver of the view owns the document.
        return new TextDocument(new ChunkReader(source.Provider, source.Path, handle), source.Path, format, length);
#pragma warning restore CA2000
    }
}
