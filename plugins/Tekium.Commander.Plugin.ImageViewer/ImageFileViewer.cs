using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.ImageViewer;

/// <summary>
/// Shows a file as an image when its first bytes are those of a format the app decodes (docs/adr/0036). Reads only the
/// headers: the app decodes the pixels.
/// </summary>
internal sealed class ImageFileViewer : IFileViewer
{
    /// <summary>A format signature: as sure as a viewer gets from the first bytes (docs/adr/0035 §3).</summary>
    internal const int Signature = 90;

    /// <summary>
    /// How far into the file the headers may go. A JPEG can put up to 64 KiB of EXIF before its frame header, and a
    /// few such segments in a row; past this the file is taken as damaged.
    /// </summary>
    internal const int MaxHeaderBytes = 1024 * 1024;

    public ViewerMatch Match(ViewerProbe probe) =>
        ImageSignature.TryRecognize(probe.Head.Span, out _) ? new Matched(Signature) : new NoMatch();

    public async ValueTask<OpenViewResult> OpenAsync(ViewerSource source, CancellationToken cancellationToken)
    {
        if (!ImageSignature.TryRecognize(source.Probe.Head.Span, out ImageEncoding encoding))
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

        OpenViewResult result = await DescribeAsync(source, handle, encoding, cancellationToken).ConfigureAwait(false);
        if (result.Value is not ImageView)
        {
            await handle.DisposeAsync().ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>Reads as far as the headers need, then hands the handle to the document.</summary>
    private static async ValueTask<OpenViewResult> DescribeAsync(ViewerSource source, IReadHandle handle, ImageEncoding encoding, CancellationToken cancellationToken)
    {
        byte[] prefix = new byte[4096];
        int filled = 0;
        while (true)
        {
            switch (ImageHeaders.Parse(encoding, prefix.AsSpan(0, filled)))
            {
                case ImageHeader header:
                    long length = handle is IRandomAccessReadHandle random ? random.Length : source.Probe.Length;
#pragma warning disable CA2000 // The receiver of the view owns the document, and the document the handle.
                    return new ImageView(new ImageDocument(handle, prefix, filled, encoding, header, length));
#pragma warning restore CA2000
                case BadHeader:
                    return new Unreadable(source.Path, UnreadableReason.Damaged);
                case NeedMore more:
                    if (more.Bytes > MaxHeaderBytes)
                    {
                        return new Unreadable(source.Path, UnreadableReason.Damaged);
                    }

                    if (more.Bytes > prefix.Length)
                    {
                        Array.Resize(ref prefix, Math.Min(MaxHeaderBytes, Math.Max(more.Bytes, prefix.Length * 2)));
                    }

                    // Read on, at least to what was asked: a short read is not the end of the file.
                    while (filled < more.Bytes)
                    {
                        ReadResult read = await handle.ReadAsync(prefix.AsMemory(filled), cancellationToken).ConfigureAwait(false);
                        switch (read)
                        {
                            case BytesRead { Count: 0 }:
                                return new Unreadable(source.Path, UnreadableReason.Damaged);   // ends inside its headers
                            case BytesRead got:
                                filled += got.Count;
                                break;
                            case Unreadable unreadable:
                                return unreadable;
                            case Unavailable unavailable:
                                return unavailable;
                            case Failed failed:
                                return failed;
                            case Cancelled cancelled:
                                return cancelled;
                        }
                    }

                    break;
            }
        }
    }
}
