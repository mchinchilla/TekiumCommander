namespace Tekium.Commander.Plugin.XlsxViewer;

/// <summary>
/// How many cells a workbook may still bring in, across its sheets (docs/adr/0039 §3). A cell is 24 bytes: four million
/// are about 100 MB.
/// </summary>
internal sealed class CellBudget(long cells)
{
    public long Remaining { get; private set; } = cells;

    public bool Spent => Remaining <= 0;

    public void Take(int cells) => Remaining -= cells;
}
