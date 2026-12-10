using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Panels;
using Tekium.Commander.Core.Search;
using Tekium.Commander.Core.Sheets;

namespace Tekium.Commander.App.Viewing;

/// <summary>
/// A workbook in a viewer window (docs/adr/0039 §5): its visible sheets, the one shown, the selected cell. Values are
/// formatted here, only for the cells the grid draws or the selection shows, in the user's culture. The workbook is
/// plain data the plugin handed over whole: the viewer holds nothing of any plugin, and unloading one never closes it.
/// </summary>
internal sealed partial class SheetViewerViewModel : ObservableObject, IOpenViewer, IAsyncDisposable
{
    private readonly RowFormat _format;
    private readonly Action<SheetViewerViewModel> _closed;
    private readonly TaskCompletionSource _closedSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CellFormat?[] _formats;
    private readonly CultureInfo _culture;
    private bool _isClosed;

    /// <summary>Every cell that holds the text in the bar; null until searched, and again once the text or a choice changes.</summary>
    private FoundMatches<SheetFound>? _matches;

    /// <summary>The search that is running; a newer one, Esc or closing cancels it.</summary>
    private CancellationTokenSource? _finding;

    public SheetViewerViewModel(Workbook workbook, string name, string location, RowFormat format, Action<SheetViewerViewModel> closed)
    {
        _format = format;
        _closed = closed;
        _culture = format.Culture;
        Workbook = workbook;
        Name = name;
        Location = location;
        FormatName = workbook.FormatName;
        SizeText = format.Size(workbook.Length);
        _formats = new CellFormat?[workbook.Styles.Count];

        // Hidden sheets stay hidden, as in a spreadsheet; a workbook of nothing but hidden sheets shows them all.
        var visible = new List<Worksheet>(workbook.Sheets.Count);
        foreach (Worksheet sheet in workbook.Sheets)
        {
            if (!sheet.Hidden)
            {
                visible.Add(sheet);
            }
        }

        Sheets = visible.Count > 0 ? visible : workbook.Sheets;
        var names = new string[Sheets.Count];
        for (int i = 0; i < names.Length; i++)
        {
            names[i] = Sheets[i].Name;
        }

        SheetNames = names;
        Find = new FindBarViewModel(format.Strings);
        Find.Requested += (_, forward) => _ = FindAsync(forward);
        Find.StopRequested += (_, _) => StopFinding();
        Find.Cleared += (_, _) =>
        {
            _matches = null;
            Found = null;
        };
        Load(0);
    }

    /// <summary>The viewer asks its window to close.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>A search selected the cell <see cref="Found"/>: the grid brings it into view.</summary>
    public event EventHandler? FoundShown;

    /// <summary>What to find in the workbook, and what the last search said (docs/adr/0061).</summary>
    public FindBarViewModel Find { get; }

    /// <summary>The cell the last search went to; null when there is none.</summary>
    [ObservableProperty]
    public partial SheetFound? Found { get; private set; }

    public Strings Strings => _format.Strings;

    public Workbook Workbook { get; }

    /// <summary>The file's name: the window's title. Data, never translated.</summary>
    public string Name { get; }

    /// <summary>Where the file is, as the address bar shows it.</summary>
    public string Location { get; }

    /// <summary>An identifier, shown as it is (invariant 11).</summary>
    public string FormatName { get; }

    public string SizeText { get; }

    /// <summary>The sheets the tabs show, in the workbook's order.</summary>
    public IReadOnlyList<Worksheet> Sheets { get; }

    /// <summary>Their names: data, never translated.</summary>
    public IReadOnlyList<string> SheetNames { get; }

    /// <summary>The sheet shown, by its index in <see cref="Sheets"/>.</summary>
    [ObservableProperty]
    public partial int SelectedSheet { get; set; }

    /// <summary>The sheet shown.</summary>
    public Worksheet Sheet { get; private set; } = null!;

    /// <summary>Where each row of the sheet starts, in points.</summary>
    public SheetAxis Rows { get; private set; } = null!;

    /// <summary>Where each column of the sheet starts, in points.</summary>
    public SheetAxis Columns { get; private set; } = null!;

    /// <summary>The selected cell's row, from 0.</summary>
    [ObservableProperty]
    public partial int SelectedRow { get; private set; }

    /// <summary>The selected cell's column, from 0.</summary>
    [ObservableProperty]
    public partial int SelectedColumn { get; private set; }

    /// <summary>The selected cell's address (<c>B12</c>): a coordinate, never translated.</summary>
    [ObservableProperty]
    public partial string Address { get; private set; } = string.Empty;

    /// <summary>The selected cell's value as it is shown, whole.</summary>
    [ObservableProperty]
    public partial string SelectedText { get; private set; } = string.Empty;

    /// <summary>Said when the sheet shown was cut short; null when it is whole.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    /// <summary>The zoom as the footer says it; the window reports it.</summary>
    [ObservableProperty]
    public partial string ZoomText { get; private set; } = string.Empty;

    /// <summary>Done once the window closed.</summary>
    public Task Closed => _closedSource.Task;

    /// <summary>Never: the workbook is the app's own data once opened.</summary>
    public bool DependsOn(string moduleId) => false;

    public void ShowZoom(double zoom) => ZoomText = Strings.ViewerImageZoom(zoom);

    /// <summary>The style of a cell, by its index; the default one for an index out of range.</summary>
    public CellStyle Style(int index) =>
        index >= 0 && index < Workbook.Styles.Count ? Workbook.Styles[index] : Workbook.Styles[0];

    /// <summary>A cell's value as the sheet shows it, with the colour its number format gives it.</summary>
    public FormattedCell Display(in SheetCell cell) => Display(cell, _formats);

    /// <summary>
    /// Goes to the next cell that holds the text, or the previous one, across every sheet shown, by the text each cell
    /// shows. The first time, every such cell is found at once, off the UI thread, so the bar can say "3 of 12"; the
    /// first step goes on from the selected cell, as a spreadsheet's Find next does.
    /// </summary>
    internal async Task FindAsync(bool forward)
    {
        if (_isClosed || !Find.TryMatcher(out ContentMatcher matcher))
        {
            return;
        }

        if (_matches is null)
        {
            StopFinding();
            using var stop = new CancellationTokenSource();
            _finding = stop;
            Find.Searching(true);
            CancellationToken token = stop.Token;
            List<SheetFound>? all = await Task.Run(() => Collect(matcher, token));
            if (_finding != stop)
            {
                return;   // a newer search took over
            }

            _finding = null;
            Find.Searching(false);
            if (all is null || _isClosed)
            {
                Find.Say(null);
                return;
            }

            _matches = new FoundMatches<SheetFound>(all);
        }

        if (_matches.Count == 0)
        {
            Found = null;
            Find.Say(Strings.ViewerFindNotFound, warning: true);
            return;
        }

        var selected = new SheetFound(SelectedSheet, SelectedRow, SelectedColumn);
        int atOrAfter = 0;
        while (atOrAfter < _matches.Count && _matches[atOrAfter].CompareTo(selected) < 0)
        {
            atOrAfter++;
        }

        int after = atOrAfter < _matches.Count && _matches[atOrAfter] == selected ? atOrAfter + 1 : atOrAfter;
        bool wrapped = _matches.Step(forward, forward ? after : atOrAfter);
        SheetFound found = _matches[_matches.Current];
        SelectedSheet = found.Sheet;
        Select(found.Row, found.Column);
        Found = found;
        Find.Say(_matches.Position(Strings, wrapped, forward));
        FoundShown?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Every cell of the sheets shown whose text holds the match, sheet by sheet, row by row; null when cancelled. It
    /// formats with a cache of its own: the grid's is used on the UI thread at the same time.
    /// </summary>
    private List<SheetFound>? Collect(ContentMatcher matcher, CancellationToken cancellationToken)
    {
        var found = new List<SheetFound>();
        var formats = new CellFormat?[_formats.Length];
        for (int s = 0; s < Sheets.Count; s++)
        {
            Worksheet sheet = Sheets[s];
            ReadOnlyMemory<SheetCell> cells = sheet.Cells;
            int row = 0;   // into sheet.Rows: both are sorted by row, so it only moves on
            for (int i = 0; i < cells.Length; i++)
            {
                if ((i & 4095) == 0 && cancellationToken.IsCancellationRequested)
                {
                    return null;
                }

                SheetCell cell = cells.Span[i];
                while (row < sheet.Rows.Count && sheet.Rows[row].Row < cell.Row)
                {
                    row++;
                }

                bool hidden = row < sheet.Rows.Count && sheet.Rows[row].Row == cell.Row && sheet.Rows[row].Hidden;
                if (cell.Kind != CellKind.Blank && !hidden && !IsHiddenColumn(sheet.Columns, cell.Column) && matcher.TryFindNext(Display(cell, formats).Text, 0, out _))
                {
                    found.Add(new SheetFound(s, cell.Row, cell.Column));
                }
            }
        }

        return found;
    }

    /// <summary>Whether <paramref name="column"/> is hidden: not shown, so a search does not go there.</summary>
    private static bool IsHiddenColumn(IReadOnlyList<SheetColumns> columns, int column)
    {
        // The ranges do not overlap and are in order: a binary search.
        int low = 0;
        int high = columns.Count - 1;
        while (low <= high)
        {
            int middle = (low + high) >>> 1;
            SheetColumns range = columns[middle];
            if (column < range.First)
            {
                high = middle - 1;
            }
            else if (column > range.Last)
            {
                low = middle + 1;
            }
            else
            {
                return range.Hidden;
            }
        }

        return false;
    }

    /// <summary>Stops the search that is running: it looks at the token every few thousand cells, so it ends at once.</summary>
    private void StopFinding() => _finding?.Cancel();

    private FormattedCell Display(in SheetCell cell, CellFormat?[] formats)
    {
        CellFormat format = Format(cell.Style, formats);
        return cell.Kind switch
        {
            CellKind.Number => format.Format(cell.Value, Workbook.Date1904, _culture),
            CellKind.Text => new FormattedCell(format.FormatText(StringAt(cell.Value)), null),
            CellKind.Boolean => new FormattedCell(cell.Value != 0 ? Strings.ViewerSheetTrue : Strings.ViewerSheetFalse, null),
            CellKind.Error => new FormattedCell(StringAt(cell.Value), null),
            // Blank, and any kind a newer contract adds: nothing to show.
            _ => new FormattedCell(string.Empty, null),
        };
    }

    /// <summary>The index in the sheet's cells of the first at or after (<paramref name="row"/>, <paramref name="column"/>).</summary>
    public int FirstCellAtOrAfter(int row, int column)
    {
        ReadOnlySpan<SheetCell> cells = Sheet.Cells.Span;
        int low = 0;
        int high = cells.Length;
        while (low < high)
        {
            int middle = (low + high) >>> 1;
            ref readonly SheetCell cell = ref cells[middle];
            if (cell.Row < row || cell.Row == row && cell.Column < column)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    /// <summary>The cell at (<paramref name="row"/>, <paramref name="column"/>), if it holds a value or formatting.</summary>
    public bool TryGetCell(int row, int column, out SheetCell cell)
    {
        int index = FirstCellAtOrAfter(row, column);
        ReadOnlySpan<SheetCell> cells = Sheet.Cells.Span;
        if (index < cells.Length && cells[index].Row == row && cells[index].Column == column)
        {
            cell = cells[index];
            return true;
        }

        cell = default;
        return false;
    }

    /// <summary>The merged range that holds the cell, if any.</summary>
    public CellRange? MergedAt(int row, int column)
    {
        foreach (CellRange range in Sheet.Merged)
        {
            if (row >= range.FirstRow && row <= range.LastRow && column >= range.FirstColumn && column <= range.LastColumn)
            {
                return range;
            }
        }

        return null;
    }

    /// <summary>Selects a cell; a cell inside a merged range selects the range's first.</summary>
    public void Select(int row, int column)
    {
        row = Math.Clamp(row, 0, SheetLimits.MaxRow);
        column = Math.Clamp(column, 0, SheetLimits.MaxColumn);
        if (MergedAt(row, column) is { } merged)
        {
            (row, column) = (merged.FirstRow, merged.FirstColumn);
        }

        SelectedRow = row;
        SelectedColumn = column;
        Address = ColumnName(column) + (row + 1).ToString(CultureInfo.InvariantCulture);
        SelectedText = TryGetCell(row, column, out SheetCell cell) ? Display(cell).Text : string.Empty;
    }

    /// <summary>Moves the selection by whole cells, stepping over hidden rows and columns and out of merged ranges.</summary>
    public void Move(int rows, int columns)
    {
        int row = SelectedRow;
        int column = SelectedColumn;
        if (MergedAt(row, column) is { } merged)
        {
            row = rows > 0 ? merged.LastRow : row;
            column = columns > 0 ? merged.LastColumn : column;
        }

        row = Step(Rows, row, rows, SheetLimits.MaxRow);
        column = Step(Columns, column, columns, SheetLimits.MaxColumn);
        Select(row, column);
    }

    /// <summary>The last cell that holds a value or formatting: where Ctrl+End goes.</summary>
    public void SelectLast() => Select(Math.Max(Sheet.RowCount - 1, 0), Math.Max(Sheet.ColumnCount - 1, 0));

    /// <summary>A column's letters (<c>A</c>, <c>AB</c>, <c>XFD</c>): a coordinate, never translated.</summary>
    public static string ColumnName(int column)
    {
        Span<char> letters = stackalloc char[3];
        int at = letters.Length;
        int value = column + 1;
        while (value > 0 && at > 0)
        {
            value--;
            letters[--at] = (char)('A' + value % 26);
            value /= 26;
        }

        return new string(letters[at..]);
    }

    /// <summary>The selected cell's value as text to copy: what it shows.</summary>
    public string CopyText() => SelectedText;

    public void RequestClose() => CloseRequested?.Invoke(this, EventArgs.Empty);

    public Task CloseAsync()
    {
        if (!_isClosed)
        {
            _isClosed = true;
            StopFinding();
            _finding?.Dispose();   // the search ends on its own token: it finds itself no longer the latest and stops
            _finding = null;
            _closed(this);
            _closedSource.SetResult();
        }

        return Closed;
    }

    /// <summary>The same as <see cref="CloseAsync"/>.</summary>
    public ValueTask DisposeAsync() => new(CloseAsync());

    partial void OnSelectedSheetChanged(int value)
    {
        if (value >= 0 && value < Sheets.Count && !ReferenceEquals(Sheets[value], Sheet))
        {
            Load(value);
        }
    }

    private void Load(int index)
    {
        Sheet = Sheets[index];
        var rows = new List<AxisSpan>(Sheet.Rows.Count);
        foreach (SheetRow row in Sheet.Rows)
        {
            rows.Add(new AxisSpan(row.Row, row.Row, row.Hidden ? 0 : row.Height));
        }

        var columns = new List<AxisSpan>(Sheet.Columns.Count);
        foreach (SheetColumns span in Sheet.Columns)
        {
            columns.Add(new AxisSpan(span.First, span.Last, span.Hidden ? 0 : span.Width));
        }

        Rows = new SheetAxis(Sheet.DefaultRowHeight > 0 ? Sheet.DefaultRowHeight : 15, rows, Sheet.RowCount);
        Columns = new SheetAxis(Sheet.DefaultColumnWidth > 0 ? Sheet.DefaultColumnWidth : 48, columns, Sheet.ColumnCount);
        Notice = !Sheet.Truncated ? null
            : Sheet.RowCount == 0 ? Strings.ViewerSheetNotRead
            : Strings.ViewerSheetTruncated(Sheet.RowCount);
        OnPropertyChanged(nameof(Sheet));
        Select(Sheet.FrozenRows, Sheet.FrozenColumns);
    }

    private CellFormat Format(int style, CellFormat?[] formats)
    {
        if (style < 0 || style >= formats.Length)
        {
            return CellFormat.General;
        }

        return formats[style] ??= CellFormat.Parse(Workbook.Styles[style].NumberFormat);
    }

    private string StringAt(double index) =>
        index >= 0 && index < Workbook.Strings.Count ? Workbook.Strings[(int)index] : string.Empty;

    /// <summary>From <paramref name="from"/>, <paramref name="by"/> lines on, counting only lines with a size.</summary>
    private static int Step(SheetAxis axis, int from, int by, int max)
    {
        int at = from;
        int direction = Math.Sign(by);
        int remaining = Math.Abs(by);
        while (remaining > 0)
        {
            int next = at + direction;
            if (next < 0 || next > max)
            {
                break;
            }

            at = next;
            if (axis.Size(at) > 0)
            {
                remaining--;
            }
        }

        // Landed on a hidden line at the edge: back to the last visible one.
        while (axis.Size(at) == 0 && at != from)
        {
            at -= direction;
        }

        return at;
    }
}
