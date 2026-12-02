using System.Runtime.InteropServices;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.FileSystem.Interop;

namespace Tekium.Commander.FileSystem.Files;

/// <summary>Reads a Win32 file handle sequentially. Blocking. Unverified until CI runs on Windows.</summary>
internal sealed class WindowsReadHandle(nint handle, VfsPath path) : IReadHandle
{
    private nint _handle = handle;

    public ValueTask<ReadResult> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult<ReadResult>(new Cancelled());
        }

        if (Kernel32.ReadFile(_handle, buffer.Span, (uint)buffer.Length, out uint read, 0))
        {
            return ValueTask.FromResult<ReadResult>(new BytesRead((int)read));
        }

        return ValueTask.FromResult<ReadResult>(new Failed(path, Marshal.GetLastPInvokeError()));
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
