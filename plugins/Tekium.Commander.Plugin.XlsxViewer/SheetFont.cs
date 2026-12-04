using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.XlsxViewer;

/// <summary>One entry of the styles part's fonts.</summary>
internal readonly record struct SheetFont(RunStyle Style, double Size, ColorReference? Color);
