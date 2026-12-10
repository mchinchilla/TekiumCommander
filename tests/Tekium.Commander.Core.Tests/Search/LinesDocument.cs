using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Core.Tests.Search;

/// <summary>A text document kept in memory: lines as given, every one known from the start.</summary>
internal sealed class LinesDocument(params string[] lines) : ITextDocument
{
    /// <summary>How many reads were asked for.</summary>
    public int Reads { get; private set; }

    /// <summary>A read that reaches this line fails; none when negative.</summary>
    public int FailsAt { get; init; } = -1;

    public string EncodingName => "UTF-8";

    public long Length => lines.Length;

    public ValueTask<TextIndexResult> IndexAsync(int wanted, CancellationToken cancellationToken) =>
        cancellationToken.IsCancellationRequested ? new(new Cancelled()) : new(new TextIndexed(lines.Length, true));

    public ValueTask<TextReadResult> ReadLinesAsync(int first, int count, int maxChars, CancellationToken cancellationToken)
    {
        Reads++;
        if (cancellationToken.IsCancellationRequested)
        {
            return new(new Cancelled());
        }

        if (FailsAt >= first && FailsAt < first + count)
        {
            return new(new Failed(VfsPath.Local("/lines"), 5));
        }

        var read = new List<string>();
        for (int i = first; i < first + count && i < lines.Length; i++)
        {
            read.Add(lines[i].Length > maxChars ? lines[i][..maxChars] : lines[i]);
        }

        return new(new LinesRead(read));
    }

    public ValueTask DisposeAsync() => default;
}
