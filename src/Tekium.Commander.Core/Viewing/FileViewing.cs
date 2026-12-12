using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Core.Paths;

namespace Tekium.Commander.Core.Viewing;

/// <summary>
/// Opens a file in the viewer that recognizes it best (docs/adr/0035 §3): its head is read once, through its provider,
/// and every viewer decides on those bytes without I/O of its own.
/// </summary>
/// <param name="catalog">The providers and the viewers.</param>
internal sealed class FileViewing(ModuleCatalog catalog)
{
    /// <summary>Opens <paramref name="path"/> for viewing.</summary>
    /// <param name="path">A file.</param>
    /// <param name="cancellationToken">Cancels the opening.</param>
    /// <returns>The content and who made it, or why there is none. Never throws for I/O outcomes.</returns>
    public ValueTask<ViewResult> OpenAsync(VfsPath path, CancellationToken cancellationToken) => OpenAsync(path, asText: false, cancellationToken);

    /// <summary>
    /// Opens <paramref name="path"/> as lines of text (docs/adr/0064): the most confident viewer that gives a
    /// <see cref="TextView"/>, so a Markdown file is read as its lines. A viewer that gives anything else is let go, and
    /// the next one tried; <see cref="NoViewer"/> when none gives text.
    /// </summary>
    /// <param name="path">A file.</param>
    /// <param name="cancellationToken">Cancels the opening.</param>
    public ValueTask<ViewResult> OpenAsTextAsync(VfsPath path, CancellationToken cancellationToken) => OpenAsync(path, asText: true, cancellationToken);

    private async ValueTask<ViewResult> OpenAsync(VfsPath path, bool asText, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new Cancelled();
        }

        if (!catalog.TryGetFileSystem(path.Scheme, out IFileSystemProvider? provider))
        {
            return new NoProvider(path);
        }

        IReadOnlyList<RegisteredViewer> viewers = catalog.Viewers;
        if (viewers.Count == 0)
        {
            return new NoViewer(path);
        }

        StatResult stat = await provider.StatAsync(path, cancellationToken).ConfigureAwait(false);
        (long? statedLength, ViewResult notStated) = stat switch
        {
            // A folder, or a pipe or a device: reading one could wait forever.
            Found found when found.Entry.Kind is FileEntryKind.Directory or FileEntryKind.Other => ((long?)null, (ViewResult)new NotAFile(path)),
            Found found => (found.Entry.Size, default(ViewResult)),
            NotFound notFound => (null, notFound),
            Denied denied => (null, denied),
            Unreadable unreadable => (null, unreadable),
            Unavailable unavailable => (null, unavailable),
            Failed failed => (null, failed),
            Cancelled cancelled => (null, cancelled),
        };
        if (statedLength is not { } stated)
        {
            return notStated;
        }

        HeadResult headResult = await ReadHeadAsync(provider, path, stated, cancellationToken).ConfigureAwait(false);
        (Head? read, ViewResult notRead) = headResult switch
        {
            Head got => ((Head?)got, default(ViewResult)),
            NotFound notFound => (null, notFound),
            NotAFile notAFile => (null, notAFile),
            Denied denied => (null, denied),
            Locked locked => (null, locked),
            Unreadable unreadable => (null, unreadable),
            Unavailable unavailable => (null, unavailable),
            Failed failed => (null, failed),
            Cancelled cancelled => (null, cancelled),
        };
        if (read is not { } head)
        {
            return notRead;
        }

        string name = VfsPaths.TryGetParent(path, out _, out string? child) && child is not null ? child : path.Path;
        var probe = new ViewerProbe(name, head.Length, head.Bytes);
        // Most confident first; on a tie, the first registered (a stable sort keeps their order).
        var candidates = new List<(RegisteredViewer Viewer, int Confidence)>(viewers.Count);
        foreach (RegisteredViewer candidate in viewers)
        {
            switch (candidate.Viewer.Match(probe))
            {
                case Matched matched when matched.Confidence > 0:
                    candidates.Add((candidate, matched.Confidence));
                    break;
                case Matched:
                    break;
                case NoMatch:
                    break;
            }
        }

        if (candidates.Count == 0)
        {
            return new NoViewer(path);
        }

        RegisteredViewer[] ordered = [.. candidates.OrderByDescending(c => c.Confidence).Select(c => c.Viewer)];
        foreach (RegisteredViewer chosen in ordered)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return new Cancelled();
            }

            OpenViewResult view = await chosen.Viewer.OpenAsync(new ViewerSource(provider, path, probe), cancellationToken).ConfigureAwait(false);
            bool wanted = !asText || view switch
            {
                TextView => true,
                ImageView or PageView or RichTextView or SheetView or SlideView => false,
                NotFound or NotAFile or Denied or Locked or Unreadable or Unavailable or Failed or Cancelled => true,   // the answer, as for F3
            };
            if (!wanted)
            {
                await LetGoAsync(view).ConfigureAwait(false);
                continue;
            }

            return view switch
            {
                TextView text => new ViewOpened(text, Holders(chosen.ModuleId, path)),
                ImageView image => new ViewOpened(image, Holders(chosen.ModuleId, path)),
                PageView pages => new ViewOpened(pages, Holders(chosen.ModuleId, path)),
                RichTextView rich => new ViewOpened(rich, Holders(chosen.ModuleId, path)),
                SheetView sheets => new ViewOpened(sheets, Holders(chosen.ModuleId, path)),
                SlideView slides => new ViewOpened(slides, Holders(chosen.ModuleId, path)),
                NotFound notFound => notFound,
                NotAFile notAFile => notAFile,
                Denied denied => denied,
                Locked locked => locked,
                Unreadable unreadable => unreadable,
                Unavailable unavailable => unavailable,
                Failed failed => failed,
                Cancelled cancelled => cancelled,
            };
        }

        return new NoViewer(path);
    }

    /// <summary>Disposes what a viewer opened when it is not the text asked for.</summary>
    private static ValueTask LetGoAsync(OpenViewResult view) => view switch
    {
        ImageView image => image.Document.DisposeAsync(),
        PageView pages => pages.Document.DisposeAsync(),
        TextView text => text.Document.DisposeAsync(),
        RichTextView or SheetView or SlideView => ValueTask.CompletedTask,   // plain records: nothing held
        NotFound or NotAFile or Denied or Locked or Unreadable or Unavailable or Failed or Cancelled => ValueTask.CompletedTask,
    };

    /// <summary>The viewer's module, then the module serving each file system the path goes through.</summary>
    private string[] Holders(string viewerModule, VfsPath path)
    {
        var holders = new List<string>(3) { viewerModule };
        for (VfsPath current = path; ; current = current.Container!.File)
        {
            if (catalog.TryGetOwner(current.Scheme, out string? owner) && !holders.Contains(owner))
            {
                holders.Add(owner);
            }

            if (current.Container is null)
            {
                return [.. holders];
            }
        }
    }

    /// <summary>The first bytes, and the length: the open handle's when it knows it (a link stats as the link).</summary>
    private static async ValueTask<HeadResult> ReadHeadAsync(IFileSystemProvider provider, VfsPath path, long statedLength, CancellationToken cancellationToken)
    {
        OpenReadResult open = await provider.OpenReadAsync(path, cancellationToken).ConfigureAwait(false);
        (IReadHandle? handle, HeadResult notOpened) = open switch
        {
            Opened opened => (opened.Handle, default(HeadResult)),
            NotFound notFound => ((IReadHandle?)null, notFound),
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
            byte[] bytes = new byte[ViewerProbe.HeadLength];
            int filled = 0;
            bool ended = false;
            while (filled < bytes.Length)
            {
                switch (await handle.ReadAsync(bytes.AsMemory(filled), cancellationToken).ConfigureAwait(false))
                {
                    case BytesRead { Count: 0 }:
                        ended = true;
                        break;
                    case BytesRead read:
                        filled += read.Count;
                        continue;
                    case Unreadable unreadable:
                        return unreadable;
                    case Unavailable unavailable:
                        return unavailable;
                    case Failed failed:
                        return failed;
                    case Cancelled cancelled:
                        return cancelled;
                }

                break;
            }

            long length = handle is IRandomAccessReadHandle random ? random.Length
                : ended ? filled
                : Math.Max(statedLength, filled);
            return new Head(bytes.AsMemory(0, filled), length);
        }
    }
}
