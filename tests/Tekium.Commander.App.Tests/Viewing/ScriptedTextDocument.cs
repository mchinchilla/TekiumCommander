using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.App.Tests.Viewing;

/// <summary>A text document kept in memory, cut as the text viewer cuts; it can be made to fail every read from then on.</summary>
internal sealed class ScriptedTextDocument(IReadOnlyList<string> lines) : ITextDocument
{
    /// <summary>Every read fails from now on, as when a connection drops.</summary>
    public bool Broken { get; set; }

    public bool Disposed { get; private set; }

    public string EncodingName => "UTF-8";

    public long Length => lines.Count;

    public ValueTask<TextIndexResult> IndexAsync(int wanted, CancellationToken cancellationToken) =>
        new(new TextIndexed(lines.Count, true));

    public ValueTask<TextReadResult> ReadLinesAsync(int first, int count, int maxChars, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new(new Cancelled());
        }

        if (Broken)
        {
            return new(new Failed(VfsPath.Local("/scripted"), 5));
        }

        var read = new List<string>();
        for (int i = first; i < first + count && i < lines.Count; i++)
        {
            read.Add(lines[i].Length > maxChars ? lines[i][..maxChars] : lines[i]);
        }

        return new(new LinesRead(read));
    }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return default;
    }
}
