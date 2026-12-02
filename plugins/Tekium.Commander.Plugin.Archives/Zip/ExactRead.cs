using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Plugin.Archives.Zip;

/// <summary>Fills a buffer from a positional reader, which may return fewer bytes than asked.</summary>
internal static class ExactRead
{
    /// <returns><see cref="BytesRead"/> with fewer bytes than the buffer only at end of file; otherwise the failure.</returns>
    public static async ValueTask<ReadResult> AtAsync(IRandomAccessReadHandle handle, long offset, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            ReadResult read = await handle.ReadAtAsync(offset + total, buffer[total..], cancellationToken).ConfigureAwait(false);
            if (read.Value is not BytesRead bytes)
            {
                return read;
            }

            if (bytes.Count == 0)
            {
                break;
            }

            total += bytes.Count;
        }

        return new BytesRead(total);
    }
}
