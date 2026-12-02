using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.App.Panels;

/// <summary>The folder is inside a file that cannot be read as its format says (docs/adr/0016).</summary>
/// <param name="Reason">Damaged, encrypted or unsupported.</param>
internal readonly record struct PanelUnreadable(UnreadableReason Reason);
