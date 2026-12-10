namespace Tekium.Commander.App.Viewing;

/// <summary>A cell that holds what a search looked for (docs/adr/0061), in reading order: sheet, row, column.</summary>
/// <param name="Sheet">Which of the sheets shown, from 0.</param>
/// <param name="Row">From 0.</param>
/// <param name="Column">From 0.</param>
internal readonly record struct SheetFound(int Sheet, int Row, int Column) : IComparable<SheetFound>
{
    public int CompareTo(SheetFound other) =>
        Sheet != other.Sheet ? Sheet.CompareTo(other.Sheet)
        : Row != other.Row ? Row.CompareTo(other.Row)
        : Column.CompareTo(other.Column);

    public static bool operator <(SheetFound left, SheetFound right) => left.CompareTo(right) < 0;

    public static bool operator >(SheetFound left, SheetFound right) => left.CompareTo(right) > 0;

    public static bool operator <=(SheetFound left, SheetFound right) => left.CompareTo(right) <= 0;

    public static bool operator >=(SheetFound left, SheetFound right) => left.CompareTo(right) >= 0;
}
