using System.Buffers;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Packing;

namespace Tekium.Commander.Plugin.Archives.Packing;

/// <summary>
/// A tar being written, optionally through a compressor (docs/adr/0042 §3, 0043 §6). The standard library's TarWriter refuses a file
/// that cannot seek into an archive that cannot seek, which is every file packed onto a server: this one writes the size
/// it is given in the header, copies exactly that many bytes, and fails the step otherwise.
/// </summary>
internal sealed class TarArchiveWriter : IArchiveWriter
{
    private const int CopyBuffer = 128 * 1024;

    private readonly OutputStream _output;
    private readonly Stream _target;
    private bool _finished;

    /// <param name="output">The archive.</param>
    /// <param name="compress">Wraps the archive in the compressor, leaving it open; null for a plain tar.</param>
    public TarArchiveWriter(IWriteHandle output, Func<Stream, Stream>? compress)
    {
        _output = new OutputStream(output);
        _target = compress is null ? _output : compress(_output);
    }

    public async ValueTask<PackResult> AddDirectoryAsync(PackEntry entry, CancellationToken cancellationToken)
    {
        byte[] header = TarHeaderWriter.Build(entry.Name + "/", (byte)'5', 0, entry.UnixMode ?? 0x1ED /* 0755 */, Seconds(entry));
        return await WriteAsync(header, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<PackResult> AddFileAsync(PackEntry entry, IReadHandle content, CancellationToken cancellationToken)
    {
        byte[] header = TarHeaderWriter.Build(entry.Name, (byte)'0', entry.Size, entry.UnixMode ?? 0x1A4 /* 0644 */, Seconds(entry));
        PackResult wroteHeader = await WriteAsync(header, cancellationToken).ConfigureAwait(false);
        if (wroteHeader.Value is not Packed)
        {
            return wroteHeader;
        }

        byte[] buffer = ArrayPool<byte>.Shared.Rent(CopyBuffer);
        try
        {
            long copied = 0;
            while (true)
            {
                ReadResult read = await content.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read.Value is not BytesRead bytes)
                {
                    return Abandon(new ContentNotRead(read));
                }

                if (bytes.Count == 0)
                {
                    break;
                }

                if (copied + bytes.Count > entry.Size)
                {
                    return Abandon(new ContentChanged(entry.Size, copied + bytes.Count));
                }

                await _target.WriteAsync(buffer.AsMemory(0, bytes.Count), cancellationToken).ConfigureAwait(false);
                copied += bytes.Count;
            }

            if (copied != entry.Size)
            {
                return Abandon(new ContentChanged(entry.Size, copied));
            }

            int padding = (int)((TarHeaderWriter.Block - (copied % TarHeaderWriter.Block)) % TarHeaderWriter.Block);
            buffer.AsSpan(0, padding).Clear();
            await _target.WriteAsync(buffer.AsMemory(0, padding), cancellationToken).ConfigureAwait(false);
            return new Packed();
        }
        catch (OutputFailedException failure)
        {
            return Abandon(new OutputNotWritten(failure.Result));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Abandon(new Cancelled());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public async ValueTask<PackResult> FinishAsync(CancellationToken cancellationToken)
    {
        try
        {
            // Two empty blocks end a tar; the compressor's trailer, its CRC and length, follows when it closes.
            await _target.WriteAsync(new byte[2 * TarHeaderWriter.Block], cancellationToken).ConfigureAwait(false);
            _finished = true;
            if (!ReferenceEquals(_target, _output))
            {
                await _target.DisposeAsync().ConfigureAwait(false);
            }

            return new Packed();
        }
        catch (OutputFailedException failure)
        {
            return Abandon(new OutputNotWritten(failure.Result));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Abandon(new Cancelled());
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (!_finished)
        {
            _output.Abandon();
        }

        if (!ReferenceEquals(_target, _output))
        {
            await _target.DisposeAsync().ConfigureAwait(false);
        }

        await _output.DisposeAsync().ConfigureAwait(false);
    }

    private static long Seconds(PackEntry entry) =>
        entry.LastWriteUtcTicks > DateTime.UnixEpoch.Ticks ? (entry.LastWriteUtcTicks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerSecond : 0;

    private async ValueTask<PackResult> WriteAsync(byte[] blocks, CancellationToken cancellationToken)
    {
        try
        {
            await _target.WriteAsync(blocks, cancellationToken).ConfigureAwait(false);
            return new Packed();
        }
        catch (OutputFailedException failure)
        {
            return Abandon(new OutputNotWritten(failure.Result));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Abandon(new Cancelled());
        }
    }

    private PackResult Abandon(PackResult result)
    {
        _output.Abandon();
        return result;
    }
}
