using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Core.Search;

/// <summary>
/// Find next and Find previous in a text document (docs/adr/0061). It reads the lines a few at a time through the
/// document's own contract, so the document answers the view between two reads and a search is cancelled between them;
/// nothing of the file is kept. At the end of the file it goes on from the start, and stops where it began.
/// </summary>
internal static class TextDocumentFinder
{
    /// <summary>Lines asked for at a time.</summary>
    internal const int LinesPerRead = 256;

    /// <summary>Each line is searched this far: what a regular expression keeps of a line when finding files.</summary>
    internal const int MaxChars = ContentMatcher.LongestLine;

    /// <summary>
    /// The first match at <paramref name="from"/> or after it, or the last one that starts before it when not
    /// <paramref name="forward"/>.
    /// </summary>
    public static ValueTask<TextFindResult> FindAsync(ITextDocument document, ContentMatcher matcher, TextPosition from, bool forward, CancellationToken cancellationToken) =>
        forward ? NextAsync(document, matcher, from, cancellationToken) : PreviousAsync(document, matcher, from, cancellationToken);

    private static async ValueTask<TextFindResult> NextAsync(ITextDocument document, ContentMatcher matcher, TextPosition from, CancellationToken cancellationToken)
    {
        bool cut = false;

        // From the position to the end of the file.
        for (int first = Math.Max(0, from.Line); ; first += LinesPerRead)
        {
            TextReadResult read = await document.ReadLinesAsync(first, LinesPerRead, MaxChars, cancellationToken).ConfigureAwait(false);
            if (read.Value is not LinesRead lines)
            {
                return NotRead(read);
            }

            for (int i = 0; i < lines.Lines.Count; i++)
            {
                string text = lines.Lines[i];
                cut |= text.Length >= MaxChars;
                if (matcher.TryFindNext(text, first + i == from.Line ? from.Column : 0, out TextMatch match))
                {
                    return new TextFindHit(first + i, match.Start, match.Length, text, false);
                }
            }

            if (lines.Lines.Count < LinesPerRead)
            {
                break;
            }
        }

        // Round from the start, up to what comes before the position.
        for (int first = 0; first <= from.Line; first += LinesPerRead)
        {
            int count = Math.Min(LinesPerRead, from.Line - first + 1);
            TextReadResult read = await document.ReadLinesAsync(first, count, MaxChars, cancellationToken).ConfigureAwait(false);
            if (read.Value is not LinesRead lines)
            {
                return NotRead(read);
            }

            for (int i = 0; i < lines.Lines.Count; i++)
            {
                string text = lines.Lines[i];
                cut |= text.Length >= MaxChars;
                if (matcher.TryFindNext(text, 0, out TextMatch match) && (first + i < from.Line || match.Start < from.Column))
                {
                    return new TextFindHit(first + i, match.Start, match.Length, text, true);
                }
            }

            if (lines.Lines.Count < count)
            {
                break;
            }
        }

        return new TextNotFound(cut);
    }

    private static async ValueTask<TextFindResult> PreviousAsync(ITextDocument document, ContentMatcher matcher, TextPosition from, CancellationToken cancellationToken)
    {
        bool cut = false;
        int fromRead = Math.Max(0, from.Line) / LinesPerRead * LinesPerRead;

        // From the position back to the start of the file.
        for (int first = fromRead; first >= 0; first -= LinesPerRead)
        {
            TextReadResult read = await document.ReadLinesAsync(first, LinesPerRead, MaxChars, cancellationToken).ConfigureAwait(false);
            if (read.Value is not LinesRead lines)
            {
                return NotRead(read);
            }

            for (int i = Math.Min(lines.Lines.Count - 1, from.Line - first); i >= 0; i--)
            {
                string text = lines.Lines[i];
                cut |= text.Length >= MaxChars;
                if (matcher.TryFindPrevious(text, first + i == from.Line ? from.Column : int.MaxValue, out TextMatch match))
                {
                    return new TextFindHit(first + i, match.Start, match.Length, text, false);
                }
            }
        }

        // Round from the end: that needs the last line, so the whole file indexed.
        TextIndexResult indexed = await document.IndexAsync(int.MaxValue, cancellationToken).ConfigureAwait(false);
        int lineCount;
        switch (indexed)
        {
            case TextIndexed known:
                lineCount = known.LineCount;
                break;
            case Unreadable unreadable:
                return unreadable;
            case Unavailable unavailable:
                return unavailable;
            case Failed failed:
                return failed;
            case Cancelled cancelled:
                return cancelled;
            default:
                throw new InvalidOperationException("An index result holds one of its cases.");
        }

        for (int first = (lineCount - 1) / LinesPerRead * LinesPerRead; lineCount > 0 && first >= fromRead; first -= LinesPerRead)
        {
            TextReadResult read = await document.ReadLinesAsync(first, LinesPerRead, MaxChars, cancellationToken).ConfigureAwait(false);
            if (read.Value is not LinesRead lines)
            {
                return NotRead(read);
            }

            for (int i = lines.Lines.Count - 1; i >= 0 && first + i >= from.Line; i--)
            {
                string text = lines.Lines[i];
                cut |= text.Length >= MaxChars;
                if (matcher.TryFindPrevious(text, int.MaxValue, out TextMatch match) && (first + i > from.Line || match.Start >= from.Column))
                {
                    return new TextFindHit(first + i, match.Start, match.Length, text, true);
                }
            }
        }

        return new TextNotFound(cut);
    }

    /// <summary>A read that gave no lines, as this search's answer.</summary>
    private static TextFindResult NotRead(TextReadResult read) => read switch
    {
        Unreadable unreadable => unreadable,
        Unavailable unavailable => unavailable,
        Failed failed => failed,
        Cancelled cancelled => cancelled,
        LinesRead => throw new InvalidOperationException("Lines were read."),
    };
}
