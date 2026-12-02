using System.Runtime.InteropServices;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.FileSystem.Interop;

namespace Tekium.Commander.FileSystem.Files;

/// <summary>
/// Reads a Win32 file handle. Every read passes its offset: on a synchronous handle a read at an offset still moves the
/// file pointer, so the sequential position is kept here instead (docs/adr/0016). Blocking. Unverified until CI runs
/// on Windows.
/// </summary>
internal sealed class WindowsReadHandle(nint handle, VfsPath path, long length) : IRandomAccessReadHandle
{
    private const int ErrorHandleEof = 38;

    private nint _handle = handle;
    private long _position;

    public long Length { get; } = length;

    public ValueTask<ReadResult> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult<ReadResult>(new Cancelled());
        }

        ReadResult result = Read(buffer.Span, _position);
        if (result.Value is BytesRead bytes)
        {
            _position += bytes.Count;
        }

        return ValueTask.FromResult(result);
    }

    public ValueTask<ReadResult> ReadAtAsync(long offset, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        return ValueTask.FromResult(cancellationToken.IsCancellationRequested ? new Cancelled() : Read(buffer.Span, offset));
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

    private ReadResult Read(Span<byte> buffer, long offset)
    {
        var overlapped = new ReadOffset { OffsetLow = (uint)offset, OffsetHigh = (uint)(offset >> 32) };
        if (Kernel32.ReadFileAt(_handle, buffer, (uint)buffer.Length, out uint read, ref overlapped))
        {
            return new BytesRead((int)read);
        }

        int error = Marshal.GetLastPInvokeError();
        return error == ErrorHandleEof ? new BytesRead(0) : new Failed(path, error);
    }
}
