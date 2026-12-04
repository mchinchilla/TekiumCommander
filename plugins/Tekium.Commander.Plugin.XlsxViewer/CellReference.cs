namespace Tekium.Commander.Plugin.XlsxViewer;

/// <summary>A cell address as a workbook writes it (<c>B12</c>, <c>$B$12</c>), from 0.</summary>
internal static class CellReference
{
    /// <summary>The last row and column a workbook can have: 1,048,576 rows of 16,384 columns.</summary>
    internal const int MaxRow = 1_048_575;
    internal const int MaxColumn = 16_383;

    /// <summary>Row and column, or null when it is not an address within the sheet's bounds.</summary>
    public static (int Row, int Column)? Parse(ReadOnlySpan<char> reference)
    {
        int at = 0;
        if (at < reference.Length && reference[at] == '$')
        {
            at++;
        }

        int column = 0;
        int letters = 0;
        while (at < reference.Length && char.IsAsciiLetter(reference[at]) && letters < 3)
        {
            column = column * 26 + (char.ToUpperInvariant(reference[at]) - 'A' + 1);
            at++;
            letters++;
        }

        if (at < reference.Length && reference[at] == '$')
        {
            at++;
        }

        int row = 0;
        int digits = 0;
        while (at < reference.Length && char.IsAsciiDigit(reference[at]) && digits < 8)
        {
            row = row * 10 + (reference[at] - '0');
            at++;
            digits++;
        }

        if (at != reference.Length || letters == 0 || digits == 0 || row < 1 || row - 1 > MaxRow || column - 1 > MaxColumn)
        {
            return null;
        }

        return (row - 1, column - 1);
    }

    /// <summary>A range (<c>A1:C3</c>); a single cell is a range of one.</summary>
    public static (int FirstRow, int FirstColumn, int LastRow, int LastColumn)? ParseRange(string range)
    {
        int colon = range.IndexOf(':', StringComparison.Ordinal);
        (int Row, int Column)? first = Parse(colon < 0 ? range : range.AsSpan(0, colon));
        (int Row, int Column)? last = colon < 0 ? first : Parse(range.AsSpan(colon + 1));
        if (first is not { } a || last is not { } b)
        {
            return null;
        }

        return (Math.Min(a.Row, b.Row), Math.Min(a.Column, b.Column), Math.Max(a.Row, b.Row), Math.Max(a.Column, b.Column));
    }
}
