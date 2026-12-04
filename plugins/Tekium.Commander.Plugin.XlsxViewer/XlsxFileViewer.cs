using System.Buffers.Binary;
using System.Globalization;
using System.Xml;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.XlsxViewer;

/// <summary>
/// Shows a workbook (<c>.xlsx</c>, and its macro and template kin) as sheets of cells (docs/adr/0039). Reads the whole
/// package, then hands the app a <see cref="Workbook"/> of plain data, unformatted: nothing of the plugin stays behind.
/// </summary>
internal sealed class XlsxFileViewer : IFileViewer
{
    /// <summary>A zip whose first entries are a workbook's parts: the format's signature (docs/adr/0035 §3).</summary>
    internal const int Signature = 90;

    /// <summary>A zip, or an encrypted Office file, named as a workbook: the content agrees with the name.</summary>
    internal const int NamedAndConsistent = 60;

    /// <summary>The file is held whole in memory while it is read: past this it is not opened.</summary>
    internal const long MaxBytes = 256L * 1024 * 1024;

    /// <summary>Cells a workbook brings in at most, across its sheets: 24 bytes each, about 100 MB.</summary>
    internal const long MaxCells = 4_000_000;

    private const int ReadChunk = 256 * 1024;

    private const string FormatName = "XLSX";

    private static ReadOnlySpan<byte> OleSignature => [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];

    public ViewerMatch Match(ViewerProbe probe)
    {
        // A binary workbook (.xlsb) has its parts under xl/ too, but none of them is XML.
        if (probe.FileName.EndsWith(".xlsb", StringComparison.OrdinalIgnoreCase))
        {
            return new NoMatch();
        }

        ReadOnlySpan<byte> head = probe.Head.Span;
        if (head.StartsWith("PK\x03\x04"u8))
        {
            return NamesWorkbookPart(head) ? new Matched(Signature)
                : HasWorkbookName(probe.FileName) ? new Matched(NamedAndConsistent)
                : new NoMatch();
        }

        // Spreadsheets encrypt a workbook into an OLE compound file: it is only known to be one by its name.
        return head.StartsWith(OleSignature) && HasWorkbookName(probe.FileName) ? new Matched(NamedAndConsistent) : new NoMatch();
    }

    internal static bool HasWorkbookName(string fileName) =>
        fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".xlsm", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".xltx", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".xltm", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Walks the zip's local headers in the head: a part under <c>xl/</c> makes it a workbook. Stops at an entry whose
    /// size comes after its data (it cannot be stepped over) or at the head's end.
    /// </summary>
    internal static bool NamesWorkbookPart(ReadOnlySpan<byte> head)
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

            if (head.Slice(at + 30, nameLength).StartsWith("xl/"u8))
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

        return Parse(source.Path, content, source.Probe.Length, CultureInfo.CurrentCulture, cancellationToken);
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

    /// <summary>
    /// Reads the package. Its only failures are the file's: never an exception out of here. Built-in date and currency
    /// formats are written in <paramref name="culture"/>, as a spreadsheet shows them on the user's system.
    /// </summary>
    internal static OpenViewResult Parse(VfsPath path, byte[] content, long length, CultureInfo culture, CancellationToken cancellationToken, long maxCells = MaxCells)
    {
        if (content.AsSpan().StartsWith(OleSignature))
        {
            // Encrypted workbooks are compound files holding an "EncryptedPackage" stream; any other is a legacy .xls
            // with the wrong name.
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

            // A document or a presentation is also an Office package with a main part; a binary workbook's main part
            // is not XML. Told apart by the content type.
            if (main is null || !package.Contains(main) || package.ContentType(main) is not { } type || !IsWorkbookType(type))
            {
                return new Unreadable(path, UnreadableReason.Unsupported);
            }

            Dictionary<string, PartRelationship> relationships = package.Relationships(main);
            uint[] theme = ReadPart(package, relationships, SheetNames.ThemeType, WorkbookTheme.Read) ?? WorkbookTheme.Default;
            List<CellStyle> styles = ReadPart(package, relationships, PackageNames.StylesType, reader => WorkbookStyles.Read(reader, theme, culture))
                ?? [WorkbookStyles.Default];
            List<string> shared = [];
            if (Target(relationships, SheetNames.SharedStringsType) is { } sharedPart)
            {
                using XmlReader? reader = package.OpenXml(sharedPart);
                List<string>? read = reader is null ? null : SharedStrings.Read(reader);
                if (read is null)
                {
                    return new Unreadable(path, UnreadableReason.Unsupported);   // more text than a viewer holds
                }

                shared = read;
            }

            WorkbookPart workbook;
            using (XmlReader? reader = package.OpenXml(main))
            {
                if (reader is null)
                {
                    return new Unreadable(path, UnreadableReason.Unsupported);
                }

                workbook = WorkbookPart.Read(reader);
            }

            var strings = new SheetStrings(shared);
            var budget = new CellBudget(maxCells);
            var sheets = new List<Worksheet>(workbook.Sheets.Count);
            foreach ((string name, string id, bool hidden) in workbook.Sheets)
            {
                // Chart sheets, dialog sheets and macro sheets hold no cells: left out.
                if (!relationships.TryGetValue(id, out PartRelationship target) || target.External
                    || !target.Type.EndsWith(SheetNames.WorksheetType, StringComparison.Ordinal))
                {
                    continue;
                }

                using XmlReader? reader = package.OpenLargeXml(target.Target, out CappedReadStream? stream);
                if (reader is null || stream is null)
                {
                    continue;
                }

                var sheet = new WorksheetReader(strings, styles.Count, workbook.Date1904, budget, cancellationToken);
                Worksheet read = sheet.Read(reader, stream, name, hidden);
                if (sheet.Cancelled)
                {
                    return new Cancelled();
                }

                sheets.Add(read);
            }

            if (sheets.Count == 0)
            {
                return new Unreadable(path, UnreadableReason.Unsupported);
            }

            return new SheetView(new Workbook(FormatName, length, sheets, strings.All, styles) { Date1904 = workbook.Date1904 });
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

    private static bool IsWorkbookType(string type) =>
        type.EndsWith("main+xml", StringComparison.Ordinal)
        && (type.Contains("spreadsheetml", StringComparison.Ordinal) || type.Contains("ms-excel", StringComparison.Ordinal));

    private static string? Target(Dictionary<string, PartRelationship> relationships, string type)
    {
        foreach (PartRelationship relationship in relationships.Values)
        {
            if (!relationship.External && relationship.Type.EndsWith(type, StringComparison.Ordinal))
            {
                return relationship.Target;
            }
        }

        return null;
    }

    private static T? ReadPart<T>(OoxmlPackage package, Dictionary<string, PartRelationship> relationships, string type, Func<XmlReader, T> read)
        where T : class
    {
        if (Target(relationships, type) is not { } part)
        {
            return null;
        }

        using XmlReader? reader = package.OpenXml(part);
        return reader is null ? null : read(reader);
    }
}
