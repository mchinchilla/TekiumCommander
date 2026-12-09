using Avalonia.Input;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.Panels;

namespace Tekium.Commander.App.Views;

/// <summary>Where a drop on a panel goes and how (docs/adr/0058); <see cref="Entries"/> is null for Finder's files.</summary>
internal sealed record DropPlan(VfsPath Target, DraggedEntries? Entries, DragDropEffects Effect);
