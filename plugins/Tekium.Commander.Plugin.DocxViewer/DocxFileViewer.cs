using System.Buffers.Binary;
using System.Xml;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.DocxViewer;

/// <summary>
/// Shows a Word document (<c>.docx</c>, and its macro and template kin) as formatted text (docs/adr/0038). Reads the
/// whole package, then hands the app a <see cref="RichDocument"/> of plain data: nothing of the plugin stays behind.
/// </summary>
internal sealed class DocxFileViewer : IFileViewer
{
    /// <summary>A zip whose first entries are Word's parts: the format's signature (docs/adr/0035 §3).</summary>
    internal const int Signature = 90;

    /// <summary>A zip, or an encrypted Office file, named as a Word document: the content agrees with the name.</summary>
    internal const int NamedAndConsistent = 60;

    /// <summary>The file is held whole in memory while it is read: past this it is not opened.</summary>
    internal const long MaxBytes = 256L * 1024 * 1024;

    private const int ReadChunk = 256 * 1024;

    private const string FormatName = "DOCX";

    public ViewerMatch Match(ViewerProbe probe)
    {
        ReadOnlySpan<byte> head = probe.Head.Span;
        if (head.StartsWith("PK\x03\x04"u8))
        {
            return NamesWordPart(head) ? new Matched(Signature)
                : HasWordName(probe.FileName) ? new Matched(NamedAndConsistent)
                : new NoMatch();
        }

        // Word encrypts a document into an OLE compound file: it is only known to be one by its name.
        return head.StartsWith(OleSignature) && HasWordName(probe.FileName) ? new Matched(NamedAndConsistent) : new NoMatch();
    }

    private static ReadOnlySpan<byte> OleSignature => [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];

    internal static bool HasWordName(string fileName) =>
        fileName.EndsWith(".docx", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".docm", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".dotx", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".dotm", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Walks the zip's local headers in the head: a part under <c>word/</c> makes it a Word package. Stops at an entry
    /// whose size comes after its data (it cannot be stepped over) or at the head's end.
    /// </summary>
    internal static bool NamesWordPart(ReadOnlySpan<byte> head)
    {
        int at = 0;
        while (at + 30 <= head.Length && head[at..].StartsWith("PK\x03\x04"u8))
        {
            int flags = BinaryPrimitives.ReadUInt16LittleEndian(head[(at + 6)..]);
            long compressed = BinaryPrimitives.ReadUInt32LittleEndian(head[(at + 18)..]);
            int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(head[(at + 26)..]);
            int extraLength = BinaryPrimitives.ReadUInt16LittleEndian(head[(at + 28)..]);
            if (at + 30 + nameLength > head.Length)
            {
                return false;
            }

            if (head.Slice(at + 30, nameLength).StartsWith("word/"u8))
            {
                return true;
            }

            if ((flags & 0x08) != 0)
            {
                return false;
            }

            long next = at + 30L + nameLength + extraLength + compressed;
            if (next > head.Length)
            {
                return false;
            }

            at = (int)next;
        }

        return false;
    }

    public async ValueTask<OpenViewResult> OpenAsync(ViewerSource source, CancellationToken cancellationToken)
    {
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

        (byte[]? content, OpenViewResult notRead) = await ReadAllAsync(source, handle, cancellationToken).ConfigureAwait(false);
        if (content is null)
        {
            return notRead;
        }

        return Parse(source.Path, content, source.Probe.Length);
    }

    /// <summary>The whole file, released from the provider as soon as it is read.</summary>
    private static async ValueTask<(byte[]? Content, OpenViewResult NotRead)> ReadAllAsync(ViewerSource source, IReadHandle handle, CancellationToken cancellationToken)
    {
        await using (handle.ConfigureAwait(false))
        {
            // The length is a hint: the file may have changed since it was listed.
            using var content = new MemoryStream((int)Math.Clamp(source.Probe.Length, 0, MaxBytes));
            byte[] buffer = new byte[ReadChunk];
            while (true)
            {
                ReadResult read = await handle.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                switch (read)
                {
                    case BytesRead { Count: 0 }:
                        return (content.ToArray(), default);
                    case BytesRead got:
                        if (content.Length + got.Count > MaxBytes)
                        {
                            return (null, new Unreadable(source.Path, UnreadableReason.Unsupported));   // grew past the limit since listed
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

    /// <summary>Reads the package. Its only failures are the file's: never an exception out of here.</summary>
    internal static OpenViewResult Parse(VfsPath path, byte[] content, long length)
    {
        if (content.AsSpan().StartsWith(OleSignature))
        {
            // Encrypted Word documents are compound files holding an "EncryptedPackage" stream; any other is a legacy
            // .doc with the wrong name.
            return new Unreadable(path, content.AsSpan().IndexOf("E\0n\0c\0r\0y\0p\0t\0e\0d\0P\0a\0c\0k\0a\0g\0e\0"u8) >= 0
                ? UnreadableReason.Encrypted
                : UnreadableReason.Unsupported);
        }

        try
        {
            using var package = new OoxmlPackage(content);
            string? main = null;
            foreach (PartRelationship relationship in package.Relationships(string.Empty).Values)
            {
                if (!relationship.External && relationship.Type.EndsWith(PackageNames.OfficeDocumentType, StringComparison.Ordinal))
                {
                    main = relationship.Target;
                    break;
                }
            }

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
