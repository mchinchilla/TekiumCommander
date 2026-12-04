using System.Globalization;
using System.Xml;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.XlsxViewer;

/// <summary>
/// Reads one worksheet part: its view, sizes, cells and merged ranges (docs/adr/0039 §3). Cells come in as they are
/// stored, unformatted. A sheet larger than the workbook's cell budget, or than an XML part may be, is read up to a
/// whole row and marked truncated.
/// </summary>
internal sealed class WorksheetReader
{
    /// <summary>Merged ranges past this many are left out.</summary>
    internal const int MaxMerged = 100_000;

    /// <summary>
    /// How far before the part's limit the reader stops: the XML reader reads ahead of the element it is on, and must
    /// not meet the cut.
    /// </summary>
    private const long StopMargin = 4L * 1024 * 1024;

    /// <summary>A column of the default width at 100 %: 64 pixels, 48 points.</summary>
    private const double DefaultColumnPoints = 48;

    private readonly SheetStrings _strings;
    private readonly int _styleCount;
    private readonly bool _date1904;
    private readonly CellBudget _budget;
    private readonly CancellationToken _cancellationToken;
    private readonly List<SheetCell> _cells = [];
    private readonly List<SheetRow> _rows = [];
    private readonly List<SheetColumns> _columns = [];
    private readonly List<CellRange> _merged = [];
    private bool _sorted = true;
    private int _lastRow = -1;
    private int _lastColumn = -1;
    private int _maxRow = -1;
    private int _maxColumn = -1;
    private double _defaultRowHeight = 15;
    private double _defaultColumnWidth = DefaultColumnPoints;
    private bool _rightToLeft;
    private bool _gridLines = true;
    private int _frozenRows;
    private int _frozenColumns;
    private bool _truncated;

    public WorksheetReader(SheetStrings strings, int styleCount, bool date1904, CellBudget budget, CancellationToken cancellationToken)
    {
        _strings = strings;
        _styleCount = styleCount;
        _date1904 = date1904;
        _budget = budget;
        _cancellationToken = cancellationToken;
    }

    /// <summary>Whether reading stopped because the open was cancelled.</summary>
    public bool Cancelled { get; private set; }

    public Worksheet Read(XmlReader reader, CappedReadStream stream, string name, bool hidden)
    {
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.Depth != 1)
            {
                continue;
            }

            switch (reader.LocalName)
            {
                case "sheetViews":
                    Views(reader);
                    break;
                case "sheetFormatPr":
                    Format(reader);
                    break;
                case "cols":
                    Columns(reader);
                    break;
                case "sheetData":
                    if (!Data(reader, stream))
                    {
                        return Build(name, hidden);   // the rest of the part is not read: its merged ranges with it
                    }

                    break;
                case "mergeCells":
                    Merged(reader);
                    break;
                default:
                    OoxmlReading.Skip(reader);
                    break;
            }
        }

        return Build(name, hidden);
    }

    private Worksheet Build(string name, bool hidden)
    {
        SheetCell[] cells = [.. _cells];
        if (!_sorted)
        {
            Array.Sort(cells, static (a, b) => a.Row != b.Row ? a.Row.CompareTo(b.Row) : a.Column.CompareTo(b.Column));
        }

        _columns.Sort(static (a, b) => a.First.CompareTo(b.First));
        _rows.Sort(static (a, b) => a.Row.CompareTo(b.Row));
        return new Worksheet(name, cells)
        {
            RowCount = _maxRow + 1,
            ColumnCount = _maxColumn + 1,
            DefaultColumnWidth = _defaultColumnWidth,
            DefaultRowHeight = _defaultRowHeight,
            Columns = WithoutOverlaps(_columns),
            Rows = _rows,
            Merged = _merged,
            FrozenRows = _frozenRows,
            FrozenColumns = _frozenColumns,
            RightToLeft = _rightToLeft,
            ShowGridLines = _gridLines,
            Hidden = hidden,
            Truncated = _truncated,
        };
    }

    private void Views(XmlReader reader)
    {
        if (reader.IsEmptyElement)
        {
            return;
        }

        int depth = reader.Depth;
        bool first = true;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (!first || reader.LocalName != "sheetView")
            {
                OoxmlReading.Skip(reader);
                continue;
            }

            first = false;
            _rightToLeft = OoxmlReading.OnOffAttribute(reader, "rightToLeft");
            _gridLines = OoxmlReading.Attribute(reader, "showGridLines") is not ("0" or "false");
            if (reader.IsEmptyElement)
            {
                continue;
            }

            int viewDepth = reader.Depth;
            while (OoxmlReading.NextChild(reader, viewDepth))
            {
                if (reader.LocalName == "pane" && OoxmlReading.Attribute(reader, "state") is "frozen" or "frozenSplit")
                {
                    _frozenColumns = (int)Math.Clamp(OoxmlReading.Number(reader, "xSplit") ?? 0, 0, CellReference.MaxColumn);
                    _frozenRows = (int)Math.Clamp(OoxmlReading.Number(reader, "ySplit") ?? 0, 0, CellReference.MaxRow);
                }

                OoxmlReading.Skip(reader);
            }
        }
    }

    private void Format(XmlReader reader)
    {
        if (OoxmlReading.Number(reader, "defaultRowHeight") is double height && height > 0)
        {
            _defaultRowHeight = Math.Min(height, 409);
        }

        if (OoxmlReading.Number(reader, "defaultColWidth") is double width && width > 0)
        {
            _defaultColumnWidth = ColumnPoints(width);
        }
        else if (OoxmlReading.Number(reader, "baseColWidth") is double characters && characters > 0)
        {
            // Characters of the default font's digit width, with 5 pixels of margin, rounded up to 8 pixels.
            _defaultColumnWidth = Math.Ceiling((Math.Min(characters, 255) * 7 + 5) / 8) * 8 * 0.75;
        }

        OoxmlReading.Skip(reader);
    }

    /// <summary>A width in characters as stored (margin included) in points: 7 pixels a character, at 96 pixels an inch.</summary>
    internal static double ColumnPoints(double characters)
    {
        characters = Math.Clamp(characters, 0, 255);
        double pixels = Math.Truncate((256 * characters + Math.Truncate(128.0 / 7)) / 256 * 7);
        return pixels * 0.75;
    }

    private void Columns(XmlReader reader)
    {
        if (reader.IsEmptyElement)
        {
            return;
        }

        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (reader.LocalName == "col" && _columns.Count <= CellReference.MaxColumn
                && OoxmlReading.Integer(reader, "min") is int min && OoxmlReading.Integer(reader, "max") is int max
                && min >= 1 && max >= min)
            {
                bool hidden = OoxmlReading.OnOffAttribute(reader, "hidden");
                double width = OoxmlReading.Number(reader, "width") is double characters ? ColumnPoints(characters) : _defaultColumnWidth;
                if (hidden || Math.Abs(width - _defaultColumnWidth) > 0.01)
                {
                    _columns.Add(new SheetColumns(min - 1, Math.Min(max, CellReference.MaxColumn + 1) - 1, width, hidden));
                }
            }

            OoxmlReading.Skip(reader);
        }
    }

    /// <summary>The rows; false when reading stopped before the end of the part.</summary>
    private bool Data(XmlReader reader, CappedReadStream stream)
    {
        if (reader.IsEmptyElement)
        {
            return true;
        }

        int depth = reader.Depth;
        int rowsRead = 0;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (reader.LocalName != "row")
            {
                OoxmlReading.Skip(reader);
                continue;
            }

            if (_budget.Spent || stream.Position > OoxmlPackage.MaxPartBytes - StopMargin)
            {
                _truncated = true;
                return false;
            }

            if (++rowsRead % 4096 == 0 && _cancellationToken.IsCancellationRequested)
            {
                Cancelled = true;
                return false;
            }

            Row(reader);
        }

        return true;
    }

    private void Row(XmlReader reader)
    {
        int row = OoxmlReading.Integer(reader, "r") is int r && r >= 1 && r - 1 <= CellReference.MaxRow ? r - 1 : _lastRow + 1;
        if (row > CellReference.MaxRow)
        {
            OoxmlReading.Skip(reader);
            return;
        }

        _sorted &= row > _lastRow;
        _lastRow = row;
        _lastColumn = -1;
        bool hidden = OoxmlReading.OnOffAttribute(reader, "hidden");
        double? height = OoxmlReading.Number(reader, "ht");
        if (hidden || height is double points && Math.Abs(points - _defaultRowHeight) > 0.01)
        {
            _rows.Add(new SheetRow(row, Math.Clamp(height ?? _defaultRowHeight, 0, 409), hidden));
        }

        if (reader.IsEmptyElement)
        {
            return;
        }

        int before = _cells.Count;
        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (reader.LocalName == "c")
            {
                Cell(reader, row);
            }
            else
            {
                OoxmlReading.Skip(reader);
            }
        }

        _budget.Take(_cells.Count - before);
    }

    private void Cell(XmlReader reader, int row)
    {
        int column = OoxmlReading.Attribute(reader, "r") is { } address && CellReference.Parse(address) is { } at ? at.Column : _lastColumn + 1;
        if (column > CellReference.MaxColumn)
        {
            OoxmlReading.Skip(reader);
            return;
        }

        _sorted &= column > _lastColumn;
        _lastColumn = column;
        int style = OoxmlReading.Integer(reader, "s") is int s && s >= 0 && s < _styleCount ? s : 0;
        string type = OoxmlReading.Attribute(reader, "t") ?? "n";
        string? value = null;
        string? inline = null;
        if (!reader.IsEmptyElement)
        {
            int depth = reader.Depth;
            while (OoxmlReading.NextChild(reader, depth))
            {
                switch (reader.LocalName)
                {
                    case "v":
                        value = OoxmlReading.Text(reader);
                        break;
                    case "is":
                        inline = CellText.Read(reader);
                        break;
                    default:
                        OoxmlReading.Skip(reader);   // the formula: its last result is the value
                        break;
                }
            }
        }

        SheetCell? cell = type switch
        {
            "s" => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) && index >= 0 && index < _strings.Shared
                ? new SheetCell(row, column, style, CellKind.Text, index)
                : null,
            "inlineStr" => inline is null ? null : new SheetCell(row, column, style, CellKind.Text, _strings.Add(inline)),
            "str" => value is null ? null : new SheetCell(row, column, style, CellKind.Text, _strings.Add(CellText.Unescape(value))),
            "b" => value is null ? null : new SheetCell(row, column, style, CellKind.Boolean, value is "1" or "true" ? 1 : 0),
            "e" => value is null ? null : new SheetCell(row, column, style, CellKind.Error, _strings.Add(value)),
            "d" => value is not null && Serial(value) is double serial ? new SheetCell(row, column, style, CellKind.Number, serial) : null,
            _ => value is not null && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number)
                ? new SheetCell(row, column, style, CellKind.Number, number)
                : null,
        };

        // A cell with no value still shows its fill and borders. Empty text is a value, as in a spreadsheet: it shows
        // nothing, but text from the cell before it stops there.
        cell ??= style != 0 ? new SheetCell(row, column, style, CellKind.Blank, 0) : null;
        if (cell is { } found)
        {
            _cells.Add(found);
            _maxRow = Math.Max(_maxRow, row);
            _maxColumn = Math.Max(_maxColumn, column);
        }
    }

    /// <summary>An ISO 8601 date (<c>t="d"</c>) as a serial in the workbook's date system.</summary>
    private double? Serial(string iso)
    {
        if (!DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime date))
        {
            return null;
        }

        double serial = (date - new DateTime(1899, 12, 30, 0, 0, 0, DateTimeKind.Utc)).TotalDays;
        if (!_date1904 && serial < 61)
        {
            serial -= 1;   // before 1900-03-01 the serials skip no false leap day
        }

        return _date1904 ? serial - 1462 : serial;
    }

    private void Merged(XmlReader reader)
    {
        if (reader.IsEmptyElement)
        {
            return;
        }

        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (reader.LocalName == "mergeCell" && _merged.Count < MaxMerged
                && OoxmlReading.Attribute(reader, "ref") is { } range && CellReference.ParseRange(range) is { } cells)
            {
                _merged.Add(new CellRange(cells.FirstRow, cells.FirstColumn, cells.LastRow, cells.LastColumn));
                _maxRow = Math.Max(_maxRow, cells.LastRow);
                _maxColumn = Math.Max(_maxColumn, cells.LastColumn);
            }

            OoxmlReading.Skip(reader);
        }
    }

    /// <summary>Column ranges in order with no overlap: where two overlap, the earlier wins.</summary>
    private static List<SheetColumns> WithoutOverlaps(List<SheetColumns> columns)
    {
        var kept = new List<SheetColumns>(columns.Count);
        int next = 0;
        foreach (SheetColumns span in columns)
        {
            int first = Math.Max(span.First, next);
            if (first <= span.Last)
            {
                kept.Add(span with { First = first });
                next = span.Last + 1;
            }
        }

        return kept;
    }
}
