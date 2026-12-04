using System.Xml;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.DocxViewer;

/// <summary>
/// Shows a Word document (<c>.docx</c>, and its macro and template kin) as formatted text (docs/adr/0038). Reads the
/// whole package, then hands the app a <see cref="RichDocument"/> of plain data: nothing of the plugin stays behind.
/// </summary>
internal sealed class DocxFileViewer : IFileViewer
{
    private const string FormatName = "DOCX";

    public ViewerMatch Match(ViewerProbe probe)
    {
        ReadOnlySpan<byte> head = probe.Head.Span;
        if (head.StartsWith(OfficeFile.ZipSignature))
        {
            return OfficeFile.NamesPartUnder(head, "word/"u8) ? new Matched(OfficeFile.Signature)
                : HasWordName(probe.FileName) ? new Matched(OfficeFile.NamedAndConsistent)
                : new NoMatch();
        }

        // Word encrypts a document into an OLE compound file: it is only known to be one by its name.
        return head.StartsWith(OfficeFile.OleSignature) && HasWordName(probe.FileName) ? new Matched(OfficeFile.NamedAndConsistent) : new NoMatch();
    }

    internal static bool HasWordName(string fileName) =>
        fileName.EndsWith(".docx", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".docm", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".dotx", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".dotm", StringComparison.OrdinalIgnoreCase);

    public async ValueTask<OpenViewResult> OpenAsync(ViewerSource source, CancellationToken cancellationToken)
    {
        (byte[]? content, OpenViewResult notRead) = await OfficeFile.ReadAsync(source, cancellationToken).ConfigureAwait(false);
        return content is null ? notRead : Parse(source.Path, content, source.Probe.Length);
    }

    /// <summary>Reads the package. Its only failures are the file's: never an exception out of here.</summary>
    internal static OpenViewResult Parse(VfsPath path, byte[] content, long length)
    {
        if (content.AsSpan().StartsWith(OfficeFile.OleSignature))
        {
            return new Unreadable(path, OfficeFile.CompoundFileReason(content));
        }

        try
        {
            using var package = new OoxmlPackage(content);
            string? main = OfficeFile.MainPart(package);

            // A spreadsheet or a presentation is also an Office package with a main part: told apart by its content type.
            if (main is null
                || !package.Contains(main)
                || package.ContentType(main) is string type && !type.Contains("wordprocessingml", StringComparison.Ordinal))
            {
                return new Unreadable(path, UnreadableReason.Unsupported);
            }

            Dictionary<string, PartRelationship> relationships = package.Relationships(main);
            WordStyles styles = ReadPart(package, relationships, PackageNames.StylesType, WordStyles.Read) ?? WordStyles.None;
            WordNumbering numbering = ReadPart(package, relationships, OoxmlNames.NumberingType, WordNumbering.Read) ?? WordNumbering.None;
            using XmlReader? body = package.OpenXml(main);
            if (body is null)
            {
                return new Unreadable(path, UnreadableReason.Unsupported);   // larger than a viewer reads
            }

            var reader = new DocumentReader(package, styles, numbering, relationships);
            List<DocumentBlock> blocks = reader.Read(body);
            return reader.TooLarge
                ? new Unreadable(path, UnreadableReason.Unsupported)   // more than a viewer shows
                : new RichTextView(new RichDocument(FormatName, length, blocks));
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

    private static T? ReadPart<T>(OoxmlPackage package, Dictionary<string, PartRelationship> relationships, string type, Func<XmlReader, T> read)
        where T : class
    {
        foreach (PartRelationship relationship in relationships.Values)
        {
            if (relationship.External || !relationship.Type.EndsWith(type, StringComparison.Ordinal))
            {
                continue;
            }

            using XmlReader? reader = package.OpenXml(relationship.Target);
            if (reader is not null)
            {
                return read(reader);
            }
        }

        return null;
    }
}
