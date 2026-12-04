namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>
/// A text file as lines, read on demand: never whole, so a log of several GB opens at once (docs/adr/0035 §5). One call
/// runs at a time; calls from different threads wait their turn.
/// </summary>
public interface ITextDocument : IAsyncDisposable
{
    /// <summary>The encoding read, as an identifier (<c>UTF-8</c>, <c>UTF-16LE</c>, <c>windows-1252</c>). Never translated.</summary>
    string EncodingName { get; }

    /// <summary>The file's length in bytes.</summary>
    long Length { get; }

    /// <summary>Finds line starts until at least <paramref name="lines"/> lines are known, or the end of the file.</summary>
    /// <param name="lines">How many lines to know.</param>
    /// <param name="cancellationToken">Cancels the indexing; what was indexed stays.</param>
    /// <returns>How many lines are known, and whether that is all of them.</returns>
    ValueTask<TextIndexResult> IndexAsync(int lines, CancellationToken cancellationToken);

    /// <summary>Reads lines <paramref name="first"/> onwards, indexing as far as needed.</summary>
    /// <param name="first">The first line, from 0.</param>
    /// <param name="count">How many lines; fewer come back at the end of the file.</param>
    /// <param name="maxChars">Each line is cut to this many characters.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The lines, without their line breaks.</returns>
    ValueTask<TextReadResult> ReadLinesAsync(int first, int count, int maxChars, CancellationToken cancellationToken);
}
