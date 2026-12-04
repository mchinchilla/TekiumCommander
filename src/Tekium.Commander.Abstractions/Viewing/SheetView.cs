namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>
/// The file is shown as sheets of cells the app draws as a grid (docs/adr/0039): a workbook, read whole by the plugin.
/// </summary>
/// <param name="Workbook">Plain data: the app keeps it with nothing of the plugin's in it.</param>
public readonly record struct SheetView(Workbook Workbook);
