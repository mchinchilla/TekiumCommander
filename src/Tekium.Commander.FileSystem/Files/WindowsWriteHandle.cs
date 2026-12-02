using System.Runtime.InteropServices;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.FileSystem.Interop;

namespace Tekium.Commander.FileSystem.Files;

/// <summary>Writes a new Win32 file sequentially; commit sets the last write time and closes. Unverified until CI runs on Windows.</summary>
internal sealed class WindowsWriteHandle(nint handle, VfsPath path) : IWriteHandle
{
    private nint _handle = handle;

    public ValueTask<WriteResult> WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult<WriteResult>(new Cancelled());
        }

        ReadOnlySpan<byte> rest = buffer.Span;
        while (rest.Length > 0)
        {
            if (!Kernel32.WriteFile(_handle, rest, (uint)rest.Length, out uint written, 0))
            {
                int error = Marshal.GetLastPInvokeError();
                return ValueTask.FromResult<WriteResult>(NativeErrors.Classify(error) == NativeError.NoSpace ? new NoSpace(path) : new Failed(path, error));
            }

            rest = rest[(int)written..];
        }

        return ValueTask.FromResult<WriteResult>(new Written());
    }

    public ValueTask<CommitResult> CommitAsync(EntrySnapshot source, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult<CommitResult>(new Cancelled());
        }

        // Best effort, like on Unix: the content is what matters.
        Kernel32.SetFileTime(_handle, 0, 0, new DateTime(source.LastWriteUtcTicks, DateTimeKind.Utc).ToFileTimeUtc());
        nint handle = Interlocked.Exchange(ref _handle, Kernel32.InvalidHandle);
        if (Kernel32.CloseHandle(handle))
        {
            return ValueTask.FromResult<CommitResult>(new Committed());
        }

        int error = Marshal.GetLastPInvokeError();
        return ValueTask.FromResult<CommitResult>(NativeErrors.Classify(error) == NativeError.NoSpace ? new NoSpace(path) : new Failed(path, error));
    }

    public ValueTask DisposeAsync()
    {
        nint handle = Interlocked.Exchange(ref _handle, Kernel32.InvalidHandle);
        if (handle != Kernel32.InvalidHandle)
        {
            Kernel32.CloseHandle(handle);
        }

        return ValueTask.CompletedTask;
    }
}
