using System.Runtime.InteropServices;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.FileSystem.Interop;

namespace Tekium.Commander.FileSystem.Files;

/// <summary>Reads a file descriptor sequentially. Blocking: called from the pool.</summary>
internal sealed class UnixReadHandle(int descriptor, VfsPath path) : IReadHandle
{
    private int _descriptor = descriptor;

    public ValueTask<ReadResult> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult<ReadResult>(new Cancelled());
        }

        while (true)
        {
            nint read = LibC.Read(_descriptor, buffer.Span, (nuint)buffer.Length);
            if (read >= 0)
            {
                return ValueTask.FromResult<ReadResult>(new BytesRead((int)read));
            }

            int error = Marshal.GetLastPInvokeError();
            if (NativeErrors.Classify(error) != NativeError.Interrupted)
            {
                return ValueTask.FromResult<ReadResult>(new Failed(path, error));
            }
        }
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
}
