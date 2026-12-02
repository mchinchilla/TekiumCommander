using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Listing;

namespace Tekium.Commander.App.ViewModels;

/// <summary>
/// A load started before the window exists (startup), with the view settings it was started under. The first
/// navigation to the same path with the same settings adopts it; any other navigation cancels and discards it.
/// </summary>
internal sealed record EarlyLoad(VfsPath Path, SortSpec Sort, bool ShowHidden, string FilterText, CancellationTokenSource Loading, Task<PanelFetch> Work);
