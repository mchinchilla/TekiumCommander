using System.Xml;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.XlsxViewer;

/// <summary>The workbook part: its sheets in order, and its date system.</summary>
internal sealed class WorkbookPart
{
    /// <summary>A workbook holds at most this many sheets here; the rest are left out.</summary>
    internal const int MaxSheets = 4096;

    public List<(string Name, string RelationshipId, bool Hidden)> Sheets { get; } = [];

    public bool Date1904 { get; private set; }

    public static WorkbookPart Read(XmlReader reader)
    {
        var workbook = new WorkbookPart();
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || !SheetNames.IsIn(reader))
            {
                continue;
            }

            if (reader.LocalName == "workbookPr")
            {
                workbook.Date1904 = OoxmlReading.OnOffAttribute(reader, "date1904");
            }
            else if (reader.LocalName == "sheet" && workbook.Sheets.Count < MaxSheets
                && OoxmlReading.RelationshipAttribute(reader, "id") is { } id)
            {
                string name = OoxmlReading.Attribute(reader, "name") ?? string.Empty;
                bool hidden = OoxmlReading.Attribute(reader, "state") is "hidden" or "veryHidden";
                workbook.Sheets.Add((name, id, hidden));
            }
        }

        return workbook;
    }
}
