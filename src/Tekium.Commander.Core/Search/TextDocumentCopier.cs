using System.Text;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Core.Search;

/// <summary>
/// The text between two places of a text document (docs/adr/0068). It reads the lines again through the document's own
/// contract, a few at a time: what a viewer keeps of them is cut and has its tabs expanded, and a copy is what the file
/// says. The document answers the view between two reads, and a copy is cancelled between them.
/// </summary>
internal static class TextDocumentCopier
{
    /// <summary>What a copy takes at most: 64 MB in memory. Past it nothing is copied.</summary>
    internal const int MaxChars = 32 * 1024 * 1024;

    /// <summary>Lines asked for at a time.</summary>
    internal const int LinesPerRead = 64;

    /// <summary>Each line is read this far with the others; a longer one is read again on its own.</summary>
    internal const int CharsPerLine = 64 * 1024;

    /// <summary>A document multiplies the characters asked for by the bytes each may take: this never overflows.</summary>
    private const int MaxCharsPerRead = int.MaxValue / 8;

    /// <summary>The end of the document, however long it is.</summary>
    public static readonly TextPosition EndOfFile = new(int.MaxValue, int.MaxValue);

    /// <summary>
    /// The text from <paramref name="from"/> up to <paramref name="to"/>, by characters of the file's lines; a column
    /// past a line's end is its end. Lines are joined by <paramref name="lineBreak"/>: the document does not say which
    /// break each one had.
    /// </summary>
    public static async ValueTask<TextCopyResult> CopyAsync(ITextDocument document, TextPosition from, TextPosition to, string lineBreak, int maxChars, CancellationToken cancellationToken)
    {
        var text = new StringBuilder();
        for (long first = from.Line; first <= to.Line; first += LinesPerRead)
        {
            int count = (int)Math.Min(LinesPerRead, to.Line - first + 1);
            TextReadResult read = await document.ReadLinesAsync((int)first, count, CharsPerLine, cancellationToken).ConfigureAwait(false);
            if (read.Value is not LinesRead lines)
            {
                return NotRead(read);
            }

            for (int i = 0; i < lines.Lines.Count; i++)
            {
                int index = (int)first + i;
                string line = lines.Lines[i];
                int start = index == from.Line ? from.Column : 0;
                int end = index == to.Line ? to.Column : int.MaxValue;
                if (index > from.Line)
                {
                    text.Append(lineBreak);
                }

                // One less than asked for may already be a cut line: a document never cuts a surrogate pair in half.
                int room = Math.Max(0, maxChars - text.Length);
                if (line.Length >= CharsPerLine - 1 && start != int.MaxValue && end > line.Length)
                {
                    int wanted = (int)Math.Min(Math.Min(end, (long)start + room + 2), MaxCharsPerRead);
                    TextReadResult whole = await document.ReadLinesAsync(index, 1, wanted, cancellationToken).ConfigureAwait(false);
                    if (whole.Value is not LinesRead alone)
                    {
                        return NotRead(whole);
                    }

                    line = alone.Lines.Count > 0 ? alone.Lines[0] : string.Empty;   // gone: the file shrank meanwhile
                }

                start = Math.Min(start, line.Length);
                end = Math.Clamp(end, start, line.Length);
                if (text.Length + (end - start) > maxChars)
                {
                    return new TextTooLong(maxChars);
                }

                text.Append(line, start, end - start);
            }

            if (lines.Lines.Count < count)
            {
                break;
            }
        }

        return new TextCopied(text.ToString());
    }

    /// <summary>A read that gave no lines, as this copy's answer.</summary>
    private static TextCopyResult NotRead(TextReadResult read) => read switch
    {
        Unreadable unreadable => unreadable,
        Unavailable unavailable => unavailable,
        Failed failed => failed,
        Cancelled cancelled => cancelled,
        LinesRead => throw new InvalidOperationException("Lines were read."),
    };
}
