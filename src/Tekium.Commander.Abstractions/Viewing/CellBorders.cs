namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>The sides of a cell with a line, combined. Logical: in a right-to-left sheet, start is on the right.</summary>
[Flags]
public enum CellBorders
{
    /// <summary>No line.</summary>
    None = 0,
    /// <summary>At the start.</summary>
    Start = 1,
    /// <summary>At the end.</summary>
    End = 2,
    /// <summary>At the top.</summary>
    Top = 4,
    /// <summary>At the bottom.</summary>
    Bottom = 8,
}
