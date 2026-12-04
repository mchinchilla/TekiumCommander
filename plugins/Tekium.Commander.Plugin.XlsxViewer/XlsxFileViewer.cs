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
    /// <summary>Cells a workbook brings in at most, across its sheets: 24 bytes each, about 100 MB.</summary>
    internal const long MaxCells = 4_000_000;

    private const string FormatName = "XLSX";

    public ViewerMatch Match(ViewerProbe probe)
    {
        // A binary workbook (.xlsb) has its parts under xl/ too, but none of them is XML.
        if (probe.FileName.EndsWith(".xlsb", StringComparison.OrdinalIgnoreCase))
        {
            return new NoMatch();
        }

        ReadOnlySpan<byte> head = probe.Head.Span;
        if (head.StartsWith(OfficeFile.ZipSignature))
        {
            return OfficeFile.NamesPartUnder(head, "xl/"u8) ? new Matched(OfficeFile.Signature)
                : HasWorkbookName(probe.FileName) ? new Matched(OfficeFile.NamedAndConsistent)
                : new NoMatch();
        }

        // Spreadsheets encrypt a workbook into an OLE compound file: it is only known to be one by its name.
        return head.StartsWith(OfficeFile.OleSignature) && HasWorkbookName(probe.FileName) ? new Matched(OfficeFile.NamedAndConsistent) : new NoMatch();
    }

    internal static bool HasWorkbookName(string fileName) =>
        fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".xlsm", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".xltx", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".xltm", StringComparison.OrdinalIgnoreCase);

    public async ValueTask<OpenViewResult> OpenAsync(ViewerSource source, CancellationToken cancellationToken)
    {
        (byte[]? content, OpenViewResult notRead) = await OfficeFile.ReadAsync(source, cancellationToken).ConfigureAwait(false);
        return content is null ? notRead : Parse(source.Path, content, source.Probe.Length, CultureInfo.CurrentCulture, cancellationToken);
    }

    /// <summary>
    /// Reads the package. Its only failures are the file's: never an exception out of here. Built-in date and currency
    /// formats are written in <paramref name="culture"/>, as a spreadsheet shows them on the user's system.
    /// </summary>
    internal static OpenViewResult Parse(VfsPath path, byte[] content, long length, CultureInfo culture, CancellationToken cancellationToken, long maxCells = MaxCells)
    {
        if (content.AsSpan().StartsWith(OfficeFile.OleSignature))
        {
            return new Unreadable(path, OfficeFile.CompoundFileReason(content));
        }

        try
        {
            using var package = new OoxmlPackage(content);
            string? main = OfficeFile.MainPart(package);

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
