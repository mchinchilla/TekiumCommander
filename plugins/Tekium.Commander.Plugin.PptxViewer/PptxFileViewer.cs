using System.Xml;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>
/// Shows a presentation (<c>.pptx</c>, and its macro, template and slide show kin) as slides (docs/adr/0040). Reads the
/// whole package, then hands the app a <see cref="Presentation"/> of plain data: shapes with their geometry, fills
/// and text resolved, nothing of the plugin left behind.
/// </summary>
internal sealed class PptxFileViewer : IFileViewer
{
    private const string FormatName = "PPTX";

    public ViewerMatch Match(ViewerProbe probe)
    {
        ReadOnlySpan<byte> head = probe.Head.Span;
        if (head.StartsWith(OfficeFile.ZipSignature))
        {
            return OfficeFile.NamesPartUnder(head, "ppt/"u8) ? new Matched(OfficeFile.Signature)
                : HasPresentationName(probe.FileName) ? new Matched(OfficeFile.NamedAndConsistent)
                : new NoMatch();
        }

        // An encrypted presentation is an OLE compound file: it is only known to be one by its name.
        return head.StartsWith(OfficeFile.OleSignature) && HasPresentationName(probe.FileName) ? new Matched(OfficeFile.NamedAndConsistent) : new NoMatch();
    }

    internal static bool HasPresentationName(string fileName) =>
        fileName.EndsWith(".pptx", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".pptm", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".potx", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".potm", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".ppsx", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".ppsm", StringComparison.OrdinalIgnoreCase);

    public async ValueTask<OpenViewResult> OpenAsync(ViewerSource source, CancellationToken cancellationToken)
    {
        (byte[]? content, OpenViewResult notRead) = await OfficeFile.ReadAsync(source, cancellationToken).ConfigureAwait(false);
        return content is null ? notRead : Parse(source.Path, content, source.Probe.Length, cancellationToken);
    }

    /// <summary>Reads the package. Its only failures are the file's: never an exception out of here.</summary>
    internal static OpenViewResult Parse(VfsPath path, byte[] content, long length, CancellationToken cancellationToken, ContentBudget? budget = null)
    {
        if (content.AsSpan().StartsWith(OfficeFile.OleSignature))
        {
            return new Unreadable(path, OfficeFile.CompoundFileReason(content));
        }

        try
        {
            using var package = new OoxmlPackage(content);
            string? main = OfficeFile.MainPart(package);

            // A document or a workbook is also an Office package with a main part: told apart by its content type.
            if (main is null
                || !package.Contains(main)
                || package.ContentType(main) is string type && !type.Contains("presentationml", StringComparison.Ordinal))
            {
                return new Unreadable(path, UnreadableReason.Unsupported);
            }

            Presentation? presentation = new PresentationReader(package, budget ?? new ContentBudget()).Read(main, FormatName, length, cancellationToken);
            if (presentation is null)
            {
                return new Cancelled();
            }

            return presentation.Slides.Count == 0 ? new Unreadable(path, UnreadableReason.Unsupported) : new SlideView(presentation);
        }
        catch (InvalidDataException)
        {
            // The zip reader's only way of saying the archive or an entry's compressed data is broken: the boundary
            // with a library that has no other, as in the archives plugin (docs/adr/0017).
            return new Unreadable(path, UnreadableReason.Damaged);
        }
        catch (XmlException)
        {
            // Likewise the XML reader's, for a part that is not well-formed, holds a DTD, or was cut short.
            return new Unreadable(path, UnreadableReason.Damaged);
        }
    }
}
