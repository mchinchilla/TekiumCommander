using System.Runtime.InteropServices;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.FileSystem.Interop;

namespace Tekium.Commander.FileSystem.Files;

/// <summary>
/// Reads a file descriptor sequentially, or at any offset with <c>pread</c>, which leaves the descriptor's position
/// alone and so is safe from several threads at once (docs/adr/0016). Blocking: called from the pool.
/// </summary>
internal sealed class UnixReadHandle(int descriptor, VfsPath path, long length) : IRandomAccessReadHandle
{
    private int _descriptor = descriptor;

    public long Length { get; } = length;

    public ValueTask<ReadResult> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken) =>
        ValueTask.FromResult(cancellationToken.IsCancellationRequested ? new Cancelled() : Read(buffer.Span, -1));

    public ValueTask<ReadResult> ReadAtAsync(long offset, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        return ValueTask.FromResult(cancellationToken.IsCancellationRequested ? new Cancelled() : Read(buffer.Span, offset));
    }

    public ValueTask DisposeAsync()
    {
        int descriptor = Interlocked.Exchange(ref _descriptor, -1);
        if (descriptor >= 0)
        {
            LibC.Close(descriptor);
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>At the current position when <paramref name="offset"/> is negative.</summary>
    private ReadResult Read(Span<byte> buffer, long offset)
    {
        while (true)
        {
            nint read = offset < 0
                ? LibC.Read(_descriptor, buffer, (nuint)buffer.Length)
                : LibC.PRead(_descriptor, buffer, (nuint)buffer.Length, offset);
            if (read >= 0)
            {
                return new BytesRead((int)read);
            }

            int error = Marshal.GetLastPInvokeError();
            if (NativeErrors.Classify(error) != NativeError.Interrupted)
            {
                return new Failed(path, error);
            }
        }
    }
}
