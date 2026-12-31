using System.Text;

namespace Tekium.Commander.Core.Sheets;

/// <summary>
/// Cells as text separated by tabs, a row per line: what a spreadsheet puts on the clipboard and pastes back into cells
/// (docs/adr/0068). A cell with a tab, a break or a quote goes between quotes, or it would spill into its neighbours.
/// </summary>
/// <param name="lineBreak">What goes between rows.</param>
/// <param name="maxChars">How much it takes; past it, <see cref="Add"/> says no.</param>
internal sealed class TabbedText(string lineBreak, int maxChars)
{
    private readonly StringBuilder _text = new();
    private bool _anyRow;
    private bool _anyCell;

    public void StartRow()
    {
        if (_anyRow)
        {
            _text.Append(lineBreak);
        }

        _anyRow = true;
        _anyCell = false;
    }

    /// <summary>The row's next cell; false once the text is past its limit.</summary>
    public bool Add(string cell)
    {
        if (_anyCell)
        {
            _text.Append('\t');
        }

        _anyCell = true;
        if (cell.AsSpan().IndexOfAny("\t\r\n\"") < 0)
        {
            _text.Append(cell);
        }
        else
        {
            _text.Append('"').Append(cell.Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
        }

        return _text.Length <= maxChars;
    }

    public override string ToString() => _text.ToString();
}
