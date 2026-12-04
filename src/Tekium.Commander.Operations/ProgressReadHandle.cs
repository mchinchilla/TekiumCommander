using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Operations;

/// <summary>A file being packed, telling the operation's progress what is read of it. Owns the handle it wraps.</summary>
internal sealed class ProgressReadHandle(IReadHandle inner, OperationContext context) : IReadHandle
{
    public async ValueTask<ReadResult> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        ReadResult read = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        if (read.Value is BytesRead { Count: > 0 } bytes)
        {
            context.Advance(bytes.Count);
        }

        return read;
    }

    public ValueTask DisposeAsync() => inner.DisposeAsync();
}
