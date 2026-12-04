using System.Runtime.InteropServices;

namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>
/// One cell that holds a value, or only formatting. 24 bytes, so a sheet of millions fits in one array; the value is unformatted, and the
/// app formats only the cells on screen.
/// </summary>
/// <param name="Row">From 0.</param>
/// <param name="Column">From 0.</param>
/// <param name="Style">Its index in <see cref="Workbook.Styles"/>.</param>
/// <param name="Kind">What <paramref name="Value"/> holds.</param>
/// <param name="Value">
/// A number: the number itself (a date is a serial number with a date format). Text or an error: its index in
/// <see cref="Workbook.Strings"/>. A boolean: 1 or 0. A blank: 0.
/// </param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct SheetCell(int Row, int Column, int Style, CellKind Kind, double Value);
