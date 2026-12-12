using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Core.Tests.Viewing;

/// <summary>Matches with a fixed answer and records what it saw.</summary>
internal sealed class FakeViewer(ViewerMatch answer, Func<OpenViewResult>? open = null) : IFileViewer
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
        return ValueTask.FromResult(open is null ? new TextView(new EmptyDocument()) : open());
#pragma warning restore CA2000
    }

    internal sealed class EmptyDocument : ITextDocument
    {
        public bool Disposed { get; private set; }

        public string EncodingName => "UTF-8";

        public long Length => 0;

        public ValueTask<TextIndexResult> IndexAsync(int lines, CancellationToken cancellationToken) =>
            ValueTask.FromResult<TextIndexResult>(new TextIndexed(0, true));

        public ValueTask<TextReadResult> ReadLinesAsync(int first, int count, int maxChars, CancellationToken cancellationToken) =>
            ValueTask.FromResult<TextReadResult>(new LinesRead([]));

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>An image document that only records that it was disposed.</summary>
    internal sealed class EmptyImage : IImageDocument
    {
        public bool Disposed { get; private set; }

        public ImageEncoding Encoding => default;

        public int Width => 1;

        public int Height => 1;

        public ImageOrientation Orientation => default;

        public long Length => 0;

        public ValueTask<ReadResult> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken) =>
            ValueTask.FromResult<ReadResult>(new BytesRead(0));

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
