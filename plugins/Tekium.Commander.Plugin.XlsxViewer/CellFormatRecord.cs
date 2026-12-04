using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.XlsxViewer;

/// <summary>One entry of the styles part's <c>cellXfs</c>, as written: indexes into the other lists, and its alignment.</summary>
internal readonly record struct CellFormatRecord(
    int NumberFormat,
    int Font,
    int Fill,
    int Border,
    CellAlignment Horizontal,
    CellVerticalAlignment Vertical,
    bool Wrap,
    int Indent);
