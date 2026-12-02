using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Core.Listing;

namespace Tekium.Commander.App.ViewModels;

/// <summary>
/// What one list-and-sort pool job brings back: the outcome, its sorted view, and when each phase started.
/// <paramref name="Provisional"/>: names only, to show now and replace with the full listing (docs/adr/0012).
/// </summary>
internal readonly record struct PanelFetch(ListResult Result, SortedView? View, long Started, long Listed, long Sorted, bool Provisional);
