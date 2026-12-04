namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>Where a value sits across its cell. Logical: in a right-to-left sheet, start is on the right.</summary>
public enum CellAlignment
{
    /// <summary>By its kind: text at the start, numbers at the end, booleans and errors centred.</summary>
    General,
    /// <summary>At the start.</summary>
    Start,
    /// <summary>Centred (also across a selection).</summary>
    Center,
    /// <summary>At the end.</summary>
    End,
}
