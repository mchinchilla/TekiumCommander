using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.Operations;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Core.Paths;

namespace Tekium.Commander.App.Views;

/// <summary>
/// Drag and drop (docs/adr/0058): rows drag out of a panel to the other panel, to the favorites bar, or to Finder and
/// Explorer; files dragged in from them, or between the panels, are copied (moved with Shift, or ⌘ on macOS) after the
/// same question as F5/F6.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>How far a row goes under a pressed button before it is dragged, in device-independent pixels.</summary>
    private const double RowDragThreshold = 6;

    private PointerPressedEventArgs? _rowPress;
    private FilePanel? _rowPressPanel;
    private int _rowPressIndex = -1;

    private void WireDragDrop()
    {
        foreach (FilePanel view in (ReadOnlySpan<FilePanel>)[LeftPanel, RightPanel])
        {
            // Too: the list handles the press itself, to move the cursor.
            view.RowsList.AddHandler(PointerPressedEvent, OnRowPressed, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
            view.RowsList.AddHandler(PointerMovedEvent, OnRowMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
            view.RowsList.AddHandler(PointerReleasedEvent, (_, _) => ForgetRowPress(), RoutingStrategies.Tunnel, handledEventsToo: true);
            DragDrop.SetAllowDrop(view, true);
            view.AddHandler(DragDrop.DragOverEvent, OnPanelDragOver);
            view.AddHandler(DragDrop.DropEvent, OnPanelDrop);
        }

        DragDrop.SetAllowDrop(FavoritesBar, true);
        FavoritesBar.AddHandler(DragDrop.DragOverEvent, OnFavoritesDragOver);
        FavoritesBar.AddHandler(DragDrop.DropEvent, OnFavoritesDrop);
    }

    private void OnRowPressed(object? sender, PointerPressedEventArgs e)
    {
        ForgetRowPress();
        if (sender is not ListBox list || !e.GetCurrentPoint(list).Properties.IsLeftButtonPressed
            || (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { DataContext: FileRow { IsParent: false } } item)
        {
            return;
        }

        _rowPress = e;
        _rowPressPanel = list.FindAncestorOfType<FilePanel>();
        _rowPressIndex = list.IndexFromContainer(item);
    }

    private void ForgetRowPress()
    {
        _rowPress = null;
        _rowPressPanel = null;
        _rowPressIndex = -1;
    }

    private async void OnRowMoved(object? sender, PointerEventArgs e)
    {
        if (_rowPress is not { } press || _rowPressPanel is not { DataContext: PanelViewModel panel } || sender is not Visual list)
        {
            return;
        }

        if (!e.GetCurrentPoint(list).Properties.IsLeftButtonPressed)
        {
            ForgetRowPress();
            return;
        }

        Point from = press.GetPosition(list);
        Point at = e.GetPosition(list);
        if (Math.Abs(at.X - from.X) < RowDragThreshold && Math.Abs(at.Y - from.Y) < RowDragThreshold)
        {
            return;
        }

        int index = _rowPressIndex;
        ForgetRowPress();
        if (panel.DragSelection(index) is not { } entries)
        {
            return;
        }

        using DataTransfer data = await DragDataAsync(entries);
        DragDropEffects done = await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Copy | DragDropEffects.Move);
        if (done == DragDropEffects.Move)
        {
            // Finder moved them away: the panel lists what is left. A drop on the other panel reloads both itself.
            await panel.ReloadAsync();
        }
    }

    /// <summary>
    /// The app's own paths, any file system, for the panels and the bar; and the local ones as files, one per item, for
    /// Finder and Explorer. A server's or an archive's entries do not leave the app (docs/adr/0058).
    /// </summary>
    private async Task<DataTransfer> DragDataAsync(DraggedEntries entries)
    {
        var data = new DataTransfer();
        var first = new DataTransferItem();
        first.Set(DraggedEntries.Format, entries);
        data.Add(first);
        IStorageProvider storage = StorageProvider;
        DataTransferItem? item = first;
        foreach (VfsPath path in entries.Paths)
        {
            if (path.Scheme != VfsPath.LocalScheme || path.Container is not null)
            {
                continue;
            }

            IStorageItem? file = Contains(entries.Folders, path)
                ? await storage.TryGetFolderFromPathAsync(path.Path)
                : await storage.TryGetFileFromPathAsync(path.Path);
            if (file is null)
            {
                continue;
            }

            if (item is null)
            {
                item = new DataTransferItem();
                data.Add(item);
            }

            item.SetFile(file);
            item = null;
        }

        return data;
    }

    private static bool Contains(IReadOnlyList<VfsPath> paths, VfsPath path)
    {
        for (int i = 0; i < paths.Count; i++)
        {
            if (paths[i] == path)
            {
                return true;
            }
        }

        return false;
    }

    private void OnPanelDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = sender is FilePanel view && PlanDrop(view, e) is { } plan ? plan.Effect : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnPanelDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_viewModel is not { } viewModel || sender is not FilePanel view || PlanDrop(view, e) is not { } plan)
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }

        // Read now: the drag's data is gone once this handler returns.
        IReadOnlyList<VfsPath>? sources = plan.Entries?.Paths ?? DroppedFiles(e.DataTransfer, foldersOnly: false);
        e.DragEffects = plan.Effect;
        if (sources is not { Count: > 0 } || !CanDropInto(sources, plan.Target))
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }

        PanelViewModel to = (PanelViewModel)view.DataContext!;
        PanelViewModel other = ReferenceEquals(to, viewModel.Left) ? viewModel.Right : viewModel.Left;
        _viewModel.Activate(to);
        TransferKind kind = plan.Effect == DragDropEffects.Move ? TransferKind.Move : TransferKind.Copy;
        await viewModel.Operations.DropAsync(kind, sources, plan.Target, plan.Entries?.Source, to, other);
        view.FocusRows();
    }

    /// <summary>
    /// What a drop over <paramref name="view"/> would do: into the folder row under the pointer, else into the panel's
    /// folder; a copy, or a move with Shift (⌘ too on macOS, as in Finder). Null where nothing can go: an archive, the
    /// folder they are already in, or something that is not files.
    /// </summary>
    private DropPlan? PlanDrop(FilePanel view, DragEventArgs e)
    {
        if (view.DataContext is not PanelViewModel panel || _viewModel is not { } viewModel)
        {
            return null;
        }

        VfsPath target = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is FileRow { IsDirectory: true, IsParent: false } row
            ? VfsPaths.Child(panel.Path, row.Name)
            : panel.Path;
        if (!viewModel.Operations.CanWriteTo(target))
        {
            return null;
        }

        DraggedEntries? entries = e.DataTransfer.TryGetValue(DraggedEntries.Format);
        if (entries is null && !e.DataTransfer.Contains(DataFormat.File))
        {
            return null;
        }

        if (entries is not null && (entries.Folder == target || !CanDropInto(entries.Paths, target)))
        {
            return null;
        }

        bool move = (e.KeyModifiers & KeyModifiers.Shift) != 0 || (OperatingSystem.IsMacOS() && (e.KeyModifiers & KeyModifiers.Meta) != 0);
        DragDropEffects wanted = move ? DragDropEffects.Move : DragDropEffects.Copy;
        // The source may allow less (Finder from a read-only volume): what it allows, then.
        DragDropEffects effect = (e.DragEffects & wanted) != 0 ? wanted
            : (e.DragEffects & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy
            : (e.DragEffects & DragDropEffects.Move) != 0 ? DragDropEffects.Move
            : DragDropEffects.None;
        return effect == DragDropEffects.None ? null : new DropPlan(target, entries, effect);
    }

    /// <summary>Never a folder into itself or below it.</summary>
    private static bool CanDropInto(IReadOnlyList<VfsPath> sources, VfsPath target)
    {
        for (int i = 0; i < sources.Count; i++)
        {
            if (VfsPaths.IsSameOrUnder(target, sources[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Files from Finder or Explorer, as local paths; the ones that are not local are left out.</summary>
    private static List<VfsPath>? DroppedFiles(IDataTransfer data, bool foldersOnly)
    {
        if (data.TryGetFiles() is not { } files)
        {
            return null;
        }

        var paths = new List<VfsPath>(files.Length);
        foreach (IStorageItem file in files)
        {
            if ((!foldersOnly || file is IStorageFolder) && file.TryGetLocalPath() is { } local)
            {
                paths.Add(VfsPath.Local(local));
            }
        }

        return paths;
    }

    private void OnFavoritesDragOver(object? sender, DragEventArgs e)
    {
        bool folders = e.DataTransfer.TryGetValue(DraggedEntries.Format) is { } entries
            ? entries.Folders.Count > 0
            : e.DataTransfer.Contains(DataFormat.File);
        e.DragEffects = folders && (e.DragEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link
            : folders && (e.DragEffects & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>A folder dropped on the bar is kept where it lands, among the chips (docs/adr/0058); files are not places.</summary>
    private void OnFavoritesDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        IReadOnlyList<VfsPath>? folders = e.DataTransfer.TryGetValue(DraggedEntries.Format) is { } entries
            ? entries.Folders
            : DroppedFiles(e.DataTransfer, foldersOnly: true);
        if (folders is not { Count: > 0 })
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }

        int index = DropIndex(e.GetPosition(FavoritesStrip));
        foreach (VfsPath folder in folders)
        {
            if (!viewModel.Favorites.Contains(folder))
            {
                viewModel.Favorites.Insert(folder, index++);
            }
        }
    }
}
