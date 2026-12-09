using Avalonia.Input;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.ViewModels;

namespace Tekium.Commander.App.Panels;

/// <summary>
/// What a drag from a panel carries inside the app (docs/adr/0058): every dragged place, on any file system (a server,
/// an archive), which of them are folders, and the panel they came from. Finder and Explorer get the local ones as
/// files beside it; this is what another panel and the favorites bar read.
/// </summary>
internal sealed class DraggedEntries
{
    /// <summary>Only this process reads it: the paths are the app's own, not files the OS could hand to anyone.</summary>
    public static readonly DataFormat<DraggedEntries> Format = DataFormat.CreateInProcessFormat<DraggedEntries>("tekium-entries");

    public DraggedEntries(PanelViewModel source, IReadOnlyList<VfsPath> paths, IReadOnlyList<VfsPath> folders)
    {
        Source = source;
        Folder = source.Path;
        Paths = paths;
        Folders = folders;
    }

    /// <summary>The panel they came from: its marks go once they are copied or moved.</summary>
    public PanelViewModel Source { get; }

    /// <summary>Where they are, as the drag started: dropping them back there does nothing.</summary>
    public VfsPath Folder { get; }

    public IReadOnlyList<VfsPath> Paths { get; }

    /// <summary>The ones of <see cref="Paths"/> that are folders: what the favorites bar takes.</summary>
    public IReadOnlyList<VfsPath> Folders { get; }
}
