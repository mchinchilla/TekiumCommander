using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Plugin.Archives.Tests;

/// <summary>A file to pack, read in small pieces so writers see more than one read.</summary>
internal sealed class BytesContent(byte[] bytes) : IReadHandle
{
    private int _read;

    public ValueTask<ReadResult> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        int count = Math.Min(Math.Min(buffer.Length, 7000), bytes.Length - _read);
        bytes.AsSpan(_read, count).CopyTo(buffer.Span);
        _read += count;
        return ValueTask.FromResult<ReadResult>(new BytesRead(count));
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
