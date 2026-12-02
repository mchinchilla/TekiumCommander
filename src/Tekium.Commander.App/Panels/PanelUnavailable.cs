using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.App.Panels;

/// <summary>The folder is on a file system out of reach: a server that does not answer or refused (docs/adr/0022).</summary>
/// <param name="Reason">Why.</param>
internal readonly record struct PanelUnavailable(UnavailableReason Reason);
