using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.MarkdownViewer;

/// <summary>A whole file, read through its provider: on disk, inside an archive or on a server.</summary>
internal static class FileBytes
{
    private const int ReadChunk = 64 * 1024;

    /// <returns>The bytes; or null and why, which is <see cref="Unreadable"/> (unsupported) past <paramref name="max"/> bytes.</returns>
    public static async ValueTask<(byte[]? Content, OpenViewResult NotRead)> ReadAsync(IFileSystemProvider provider, VfsPath path, long max, CancellationToken cancellationToken)
    {
        OpenReadResult open = await provider.OpenReadAsync(path, cancellationToken).ConfigureAwait(false);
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
            return (null, notOpened);
        }

        await using (handle.ConfigureAwait(false))
        {
            using var content = new MemoryStream();
            byte[] buffer = new byte[ReadChunk];
            while (true)
            {
                ReadResult read = await handle.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                switch (read)
                {
                    case BytesRead { Count: 0 }:
                        return (content.ToArray(), default);
                    case BytesRead got:
                        if (content.Length + got.Count > max)
                        {
                            return (null, new Unreadable(path, UnreadableReason.Unsupported));   // larger than it was listed, or than allowed
                        }

                        // Into memory: nothing to cancel, and a cancelled write would throw instead of ending the read.
                        await content.WriteAsync(buffer.AsMemory(0, got.Count), CancellationToken.None).ConfigureAwait(false);
                        break;
                    case Unreadable unreadable:
                        return (null, unreadable);
                    case Unavailable unavailable:
                        return (null, unavailable);
                    case Failed failed:
                        return (null, failed);
                    case Cancelled cancelled:
                        return (null, cancelled);
                }
            }
        }
    }
}
