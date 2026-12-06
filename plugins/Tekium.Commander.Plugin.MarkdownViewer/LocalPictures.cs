using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.MarkdownViewer;

/// <summary>
/// The pictures a document shows from beside it, read before it is laid out (docs/adr/0051). One that is missing,
/// too large or not in a format the app decodes (SVG) is not an error: the document shows its description instead.
/// </summary>
internal static class LocalPictures
{
    /// <summary>The Word viewer's limits (docs/adr/0038 §3): one picture, all of them, and how many are tried.</summary>
    private const long MaxPicture = 32 * 1024 * 1024;

    private const long MaxTotal = 128 * 1024 * 1024;

    private const int MaxTried = 256;

    /// <summary>A pixel is ¾ of a point at 96 dpi: a picture shows at its own size, narrower when the page is.</summary>
    private const double PointsPerPixel = 0.75;

    /// <returns>By the address as written in the document.</returns>
    public static async ValueTask<Dictionary<string, DocumentImage>> LoadAsync(ViewerSource source, MarkdownDocument document, CancellationToken cancellationToken)
    {
        var pictures = new Dictionary<string, DocumentImage>(StringComparer.Ordinal);
        var tried = new HashSet<string>(StringComparer.Ordinal);
        long total = 0;
        foreach (string url in Addresses(document))
        {
            if (tried.Count >= MaxTried || cancellationToken.IsCancellationRequested || total >= MaxTotal)
            {
                break;
            }

            if (!tried.Add(url) || PicturePath.Resolve(source.Path, url) is not { } path)
            {
                continue;
            }

            // Asked first, so a folder, a video or anything too large is never read: `..` lets a document name any file.
            long room = Math.Min(MaxPicture, MaxTotal - total);
            StatResult stat = await source.Provider.StatAsync(path, cancellationToken).ConfigureAwait(false);
            if (stat.Value is not Found { Entry: { Kind: FileEntryKind.File } entry } || entry.Size > room)
            {
                continue;
            }

            (byte[]? content, _) = await FileBytes.ReadAsync(source.Provider, path, room, cancellationToken).ConfigureAwait(false);
            if (content is null)
            {
                continue;
            }

            total += content.Length;   // read is read, whether or not it turns out to be a picture
            if (PictureHeader.Read(content) is not { Encoding: { } encoding } header)
            {
                continue;
            }

            pictures[url] = new DocumentImage(encoding, content, header.Width * PointsPerPixel, header.Height * PointsPerPixel)
            {
                PixelWidth = header.Width,
                PixelHeight = header.Height,
            };
        }

        return pictures;
    }

    /// <summary>Every picture's address, in no order. A walk with a stack: emphasis can nest tens of thousands deep.</summary>
    private static List<string> Addresses(MarkdownDocument document)
    {
        var addresses = new List<string>();
        var pending = new Stack<MarkdownObject>();
        pending.Push(document);
        while (pending.TryPop(out MarkdownObject? node))
        {
            switch (node)
            {
                case LinkInline { IsImage: true, Url: { } url }:
                    addresses.Add(url);
                    break;
                case ContainerInline container:
                    for (Inline? child = container.FirstChild; child is not null; child = child.NextSibling)
                    {
                        pending.Push(child);
                    }

                    break;
                case ContainerBlock blocks:
                    foreach (Block child in blocks)
                    {
                        pending.Push(child);
                    }

                    break;
                case LeafBlock { Inline: { } inline }:
                    pending.Push(inline);
                    break;
            }
        }

        return addresses;
    }
}
