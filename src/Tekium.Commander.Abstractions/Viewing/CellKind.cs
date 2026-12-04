namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>What a <see cref="SheetCell"/> holds.</summary>
#pragma warning disable CA1028 // byte on purpose: it keeps SheetCell at 24 bytes.
public enum CellKind : byte
#pragma warning restore CA1028
{
    /// <summary>A number, a date or a time.</summary>
    Number,
    /// <summary>Text.</summary>
    Text,
    /// <summary>True or false: the app writes it in the user's language.</summary>
    Boolean,
    /// <summary>A formula's error, as the file writes it (<c>#DIV/0!</c>).</summary>
    Error,
    /// <summary>No value, only its formatting: a fill or borders drawn on an empty cell.</summary>
    Blank,
}
