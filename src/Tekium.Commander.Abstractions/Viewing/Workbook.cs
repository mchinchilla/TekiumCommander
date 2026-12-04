namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>
/// A workbook's sheets with their values unformatted: the app formats what is on screen (docs/adr/0039 §2). Only
/// contract types, strings and arrays: the plugin's context can be unloaded while the app still shows it.
/// </summary>
/// <param name="FormatName">The format, as the footer shows it ("XLSX"): an identifier, never translated.</param>
/// <param name="Length">The file's length in bytes.</param>
/// <param name="Sheets">The worksheets in the workbook's order, hidden ones included.</param>
/// <param name="Strings">The text of every text and error cell, by the index the cell holds.</param>
/// <param name="Styles">The formatting of cells, by the index each cell holds; index 0 is the default.</param>
public sealed record Workbook(
    string FormatName,
    long Length,
    IReadOnlyList<Worksheet> Sheets,
    IReadOnlyList<string> Strings,
    IReadOnlyList<CellStyle> Styles)
{
    /// <summary>Whether date serials count from 1904-01-01 instead of 1900-01-01 (older Mac workbooks).</summary>
    public bool Date1904 { get; init; }
}
