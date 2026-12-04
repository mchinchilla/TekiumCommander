using System.Runtime.InteropServices;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.PdfViewer;

/// <summary>Shows a PDF when its first kilobyte holds the <c>%PDF-</c> header, whatever its name (docs/adr/0037).</summary>
internal sealed class PdfFileViewer : IFileViewer
{
    /// <summary>The header at the very start: a format signature (docs/adr/0035 §3).</summary>
    internal const int Signature = 90;

    /// <summary>
    /// The header later in the first kilobyte, as readers accept: below text's 20, so a text file that mentions it
    /// (this very source, say) still opens as text. A real PDF with junk before its header is binary: text declines it.
    /// </summary>
    internal const int LateHeader = 15;

    /// <summary>
    /// The file is held whole in memory while it is open: past this it is not opened. Scanned books run to a few
    /// hundred megabytes.
    /// </summary>
    internal const long MaxBytes = 512L * 1024 * 1024;

    /// <summary>Readers accept the header anywhere in the first kilobyte (junk before it is common).</summary>
    private const int HeaderWindow = 1024;

    private const int ReadChunk = 256 * 1024;

    public ViewerMatch Match(ViewerProbe probe) =>
        probe.Head.Span.StartsWith("%PDF-"u8) ? new Matched(Signature)
        : HasHeader(probe.Head.Span) ? new Matched(LateHeader)
        : new NoMatch();

    internal static bool HasHeader(ReadOnlySpan<byte> head) =>
        head[..Math.Min(head.Length, HeaderWindow)].IndexOf("%PDF-"u8) >= 0;

    public async ValueTask<OpenViewResult> OpenAsync(ViewerSource source, CancellationToken cancellationToken)
    {
        if (!HasHeader(source.Probe.Head.Span))
        {
            return new Unreadable(source.Path, UnreadableReason.Unsupported);
        }

        if (source.Probe.Length > MaxBytes)
        {
            return new Unreadable(source.Path, UnreadableReason.Unsupported);
        }

        OpenReadResult open = await source.Provider.OpenReadAsync(source.Path, cancellationToken).ConfigureAwait(false);
        (IReadHandle? handle, OpenViewResult notOpened) = open switch
        {
            Opened opened => (opened.Handle, default(OpenViewResult)),
            NotFound notFound => ((IReadHandle?)null, (OpenViewResult)notFound),
            NotAFile notAFile => (null, notAFile),
            Denied denied => (null, denied),
            Locked locked => (null, locked),
            Unreadable unreadable => (null, unreadable),
            Unavailable unavailable => (null, unavailable),
            Failed failed => (null, failed),
            Cancelled cancelled => (null, cancelled),
        };
        if (handle is null)
        {
            return notOpened;
        }

        await using (handle.ConfigureAwait(false))
        {
            return await ReadAndOpenAsync(source, handle, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Reads the whole file into native memory (it must not move while PDFium has it), then opens it.</summary>
    private static async ValueTask<OpenViewResult> ReadAndOpenAsync(Abstractions.Viewing.ViewerSource source, IReadHandle handle, CancellationToken cancellationToken)
    {
        long capacity = Math.Max(source.Probe.Length, ReadChunk);
        nint content = Alloc(capacity);
        long filled = 0;
        byte[] buffer = new byte[ReadChunk];
        while (true)
        {
            ReadResult read = await handle.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            int count;
            switch (read)
            {
                case BytesRead got:
                    count = got.Count;
                    break;
                case Unreadable unreadable:
                    Free(content);
                    return unreadable;
                case Unavailable unavailable:
                    Free(content);
                    return unavailable;
                case Failed failed:
                    Free(content);
                    return failed;
                case Cancelled cancelled:
                    Free(content);
                    return cancelled;
                default:
                    throw new InvalidOperationException("Unreachable: every ReadResult case is handled.");
            }

            if (count == 0)
            {
                break;
            }

            if (filled + count > MaxBytes)
            {
                Free(content);
                return new Unreadable(source.Path, UnreadableReason.Unsupported);   // grew past the limit since listed
            }

            if (filled + count > capacity)
            {
                capacity = Math.Min(MaxBytes, Math.Max(capacity * 2, filled + count));
                content = Realloc(content, capacity);
            }

            Copy(buffer, count, content, filled);
            filled += count;
        }

        return Open(source, content, filled);
    }

    private static unsafe OpenViewResult Open(Abstractions.Viewing.ViewerSource source, nint content, long length) =>
        PdfDocument.Open(source.Path, (void*)content, length);

    private static unsafe nint Alloc(long bytes) => (nint)NativeMemory.Alloc((nuint)bytes);

    private static unsafe nint Realloc(nint content, long bytes) => (nint)NativeMemory.Realloc((void*)content, (nuint)bytes);

    private static unsafe void Free(nint content) => NativeMemory.Free((void*)content);

    private static unsafe void Copy(byte[] buffer, int count, nint content, long offset) =>
        buffer.AsSpan(0, count).CopyTo(new Span<byte>((byte*)content + offset, count));
}
