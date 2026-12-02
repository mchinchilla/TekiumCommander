using System.Runtime.InteropServices;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.FileSystem.Interop;

namespace Tekium.Commander.FileSystem.Files;

/// <summary>Writes a new file's descriptor sequentially; commit applies mode and time, then closes. Blocking.</summary>
internal sealed class UnixWriteHandle(int descriptor, VfsPath path) : IWriteHandle
{
    /// <summary>Mode for content whose source has no permission bits (another provider): rw-r--r--.</summary>
    private const int DefaultMode = 0x1A4;

    private int _descriptor = descriptor;

    public ValueTask<WriteResult> WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult<WriteResult>(new Cancelled());
        }

        ReadOnlySpan<byte> rest = buffer.Span;
        while (rest.Length > 0)
        {
            nint written = LibC.Write(_descriptor, rest, (nuint)rest.Length);
            if (written >= 0)
            {
                rest = rest[(int)written..];
                continue;
            }

            int error = Marshal.GetLastPInvokeError();
            NativeError kind = NativeErrors.Classify(error);
            if (kind == NativeError.Interrupted)
            {
                continue;
            }

            return ValueTask.FromResult<WriteResult>(kind == NativeError.NoSpace ? new NoSpace(path) : new Failed(path, error));
        }

        return ValueTask.FromResult<WriteResult>(new Written());
    }

    public ValueTask<CommitResult> CommitAsync(EntrySnapshot source, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult<CommitResult>(new Cancelled());
        }

        // Metadata is best effort: a volume without Unix permissions (FAT, exFAT) refuses fchmod, and the content is
        // what matters. Errors the OS delayed surface at close, and those are not ignored.
        LibC.FChmod(_descriptor, (source.UnixMode ?? DefaultMode) & UnixConstants.PermissionBits);
        (long seconds, long nanoseconds) = UnixTime.FromTicks(source.LastWriteUtcTicks);
        long omit = UnixConstants.IsMac ? UnixConstants.TimeOmit : UnixConstants.LinuxTimeOmit;
        LibC.FUtimens(_descriptor, [0, omit, seconds, nanoseconds]);

        int descriptor = Interlocked.Exchange(ref _descriptor, -1);
        if (LibC.Close(descriptor) == 0)
        {
            return ValueTask.FromResult<CommitResult>(new Committed());
        }

        int error = Marshal.GetLastPInvokeError();
        return ValueTask.FromResult<CommitResult>(NativeErrors.Classify(error) == NativeError.NoSpace ? new NoSpace(path) : new Failed(path, error));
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
