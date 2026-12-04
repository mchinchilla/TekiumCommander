using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Core.Tests.Viewing;

/// <summary>Matches with a fixed answer and records what it saw.</summary>
internal sealed class FakeViewer(ViewerMatch answer) : IFileViewer
{
    public List<ViewerProbe> Probes { get; } = [];

    /// <summary>A copy of the head seen by the last <see cref="Match"/>, which is valid only during the call.</summary>
    public byte[] LastHead { get; private set; } = [];

    public List<ViewerSource> Opened { get; } = [];

    public ViewerMatch Match(ViewerProbe probe)
    {
        Probes.Add(probe);
        LastHead = probe.Head.ToArray();
        return answer;
    }

    public ValueTask<OpenViewResult> OpenAsync(ViewerSource source, CancellationToken cancellationToken)
    {
        Opened.Add(source);
#pragma warning disable CA2000 // Ownership of the document passes to the caller with the result.
        return ValueTask.FromResult<OpenViewResult>(new TextView(new EmptyDocument()));
#pragma warning restore CA2000
    }

    internal sealed class EmptyDocument : ITextDocument
    {
        public string EncodingName => "UTF-8";

        public long Length => 0;

        public ValueTask<TextIndexResult> IndexAsync(int lines, CancellationToken cancellationToken) =>
            ValueTask.FromResult<TextIndexResult>(new TextIndexed(0, true));

        public ValueTask<TextReadResult> ReadLinesAsync(int first, int count, int maxChars, CancellationToken cancellationToken) =>
            ValueTask.FromResult<TextReadResult>(new LinesRead([]));

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
