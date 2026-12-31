using System.Text;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Core.Search;

/// <summary>The text between two places of a paged document (docs/adr/0068), a page at a time: none is kept.</summary>
internal static class PageTextCopier
{
    /// <summary>
    /// The text from <paramref name="from"/> up to <paramref name="to"/>, an index past a page's end being its end. Pages
    /// and lines are joined by <paramref name="lineBreak"/>; with nothing but breaks, as in scanned pages, it is empty. A page that cannot be read ends it: a gap would not show.
    /// </summary>
    public static async ValueTask<TextCopyResult> CopyAsync(IPageText document, PagePlace from, PagePlace to, string lineBreak, int maxChars, CancellationToken cancellationToken)
    {
        var text = new StringBuilder();
        bool any = false;
        for (int page = from.Page; page <= to.Page; page++)
        {
            PageTextResult read = await document.ReadTextAsync(page, cancellationToken).ConfigureAwait(false);
            switch (read)
            {
                case PageText found:
                    if (page > from.Page)
                    {
                        text.Append(lineBreak);
                    }

                    int start = page == from.Page ? Math.Min(from.Index, found.Text.Length) : 0;
                    int end = page == to.Page ? Math.Clamp(to.Index, start, found.Text.Length) : found.Text.Length;
                    any |= Append(text, found.Text.AsSpan(start, end - start), lineBreak);
                    if (text.Length > maxChars)
                    {
                        return new TextTooLong(maxChars);
                    }

                    break;
                case Unreadable unreadable:
                    return unreadable;
                case Failed failed:
                    return failed;
                case Cancelled cancelled:
                    return cancelled;
            }
        }

        return new TextCopied(any ? text.ToString() : string.Empty);
    }

    /// <summary>
    /// PDFium ends lines with CR LF, and gives the hyphen that breaks a word at a line's end as U+0002 (or U+FFFE): it is
    /// copied as the hyphen the page shows. Whether there was anything but breaks.
    /// </summary>
    private static bool Append(StringBuilder text, ReadOnlySpan<char> page, string lineBreak)
    {
        bool any = false;
        foreach (char c in page)
        {
            any |= c is not ('\r' or '\n');
            switch (c)
            {
                case '\r':
                    break;
                case '\n':
                    text.Append(lineBreak);
                    break;
                case '\u0002' or '\uFFFE':
                    text.Append('-');
                    break;
                default:
                    text.Append(c);
                    break;
            }
        }

        return any;
    }
}
