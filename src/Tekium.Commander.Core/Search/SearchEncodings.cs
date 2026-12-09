namespace Tekium.Commander.Core.Search;

/// <summary>Which encodings text is looked for in (docs/adr/0059); a file is searched once per encoding chosen.</summary>
[Flags]
internal enum SearchEncodings
{
    None = 0,
    Utf8 = 1,

    /// <summary>Little-endian, as Windows writes it.</summary>
    Utf16 = 2,

    /// <summary>One byte per character: what Total Commander calls ANSI, for old Western files.</summary>
    Latin1 = 4,
}
