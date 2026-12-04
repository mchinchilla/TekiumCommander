using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.Panels;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Core.Paths;
using Tekium.Commander.Core.Viewing;

namespace Tekium.Commander.App.Viewing;

/// <summary>
/// F3 (docs/adr/0035, 0036): opens a file in the viewer that recognizes it best, and keeps the viewers open so that a
/// plugin being unloaded first closes the ones that depend on it (§7). UI thread only.
/// </summary>
/// <param name="catalog">The providers and the viewers.</param>
/// <param name="format">Sizes, and the strings the problems are told in.</param>
internal sealed class ViewersViewModel(ModuleCatalog catalog, RowFormat format)
{
    private readonly FileViewing _viewing = new(catalog);
    private readonly List<IOpenViewer> _open = [];

    /// <summary>The viewers open now.</summary>
    public IReadOnlyList<IOpenViewer> Open => _open;

    /// <summary>Opens <paramref name="path"/>; the caller shows the viewer it returns and closes it through it.</summary>
    /// <param name="path">A file.</param>
    /// <param name="cancellationToken">Cancels the opening.</param>
    public async Task<ViewerOpening> OpenAsync(VfsPath path, CancellationToken cancellationToken = default)
    {
        // On the pool: a local read completes at once, and a viewer may read the whole file (a PDF) before returning.
        ViewResult result = await Task.Run(() => _viewing.OpenAsync(path, cancellationToken).AsTask(), cancellationToken);
        Localization.Strings strings = format.Strings;
        return result switch
        {
            ViewOpened opened => Show(opened, path),
            NoViewer => new ViewerProblem(strings.ViewerNoViewer),
            NoProvider => new ViewerProblem(strings.PanelErrorNoProvider(path.Scheme)),
            NotFound => new ViewerProblem(strings.ErrorNotFound),
            NotAFile => new ViewerNothing(),   // a folder: F3 does nothing there, as in other commanders
            Denied => new ViewerProblem(strings.ErrorDenied),
            Locked => new ViewerProblem(strings.ErrorLocked),
            Unreadable unreadable => new ViewerProblem(ViewProblemText.Unreadable(strings, unreadable.Reason)),
            Unavailable unavailable => new ViewerProblem(ViewProblemText.Unavailable(strings, unavailable.Reason)),
            Failed failed => new ViewerProblem(strings.ErrorFailed(failed.NativeErrorCode)),
            Cancelled => new ViewerNothing(),
        };
    }

    private ViewerOpening Show(ViewOpened opened, VfsPath path)
    {
        string name = VfsPaths.TryGetParent(path, out _, out string? child) && child is not null ? child : path.Path;
        string location = VfsPaths.Display(path);
        // The viewer goes to the window with the result, and the window closes it.
#pragma warning disable CA2000
        return opened.Content switch
        {
            TextView text => ShowText(new TextViewerViewModel(text.Document, name, location, opened.ModuleIds, format, closed => _open.Remove(closed))),
            ImageView image => ShowImage(new ImageViewerViewModel(image.Document, name, location, opened.ModuleIds, format, closed => _open.Remove(closed))),
            PageView pages => ShowPages(new PageViewerViewModel(pages.Document, name, location, opened.ModuleIds, format, closed => _open.Remove(closed))),
            RichTextView rich => ShowRichText(new RichTextViewerViewModel(rich.Document, name, location, format, closed => _open.Remove(closed))),
            SheetView sheets => ShowSheets(new SheetViewerViewModel(sheets.Workbook, name, location, format, closed => _open.Remove(closed))),
            SlideView slides => ShowSlides(new SlideViewerViewModel(slides.Presentation, name, location, format, closed => _open.Remove(closed))),
        };
#pragma warning restore CA2000
    }

    private TextViewerReady ShowText(TextViewerViewModel viewer)
    {
        _open.Add(viewer);
        viewer.Start();
        return new TextViewerReady(viewer);
    }

    private PageViewerReady ShowPages(PageViewerViewModel viewer)
    {
        _open.Add(viewer);
        return new PageViewerReady(viewer);
    }

    private RichTextViewerReady ShowRichText(RichTextViewerViewModel viewer)
    {
        _open.Add(viewer);
        return new RichTextViewerReady(viewer);
    }

    private SheetViewerReady ShowSheets(SheetViewerViewModel viewer)
    {
        _open.Add(viewer);
        return new SheetViewerReady(viewer);
    }

    private SlideViewerReady ShowSlides(SlideViewerViewModel viewer)
    {
        _open.Add(viewer);
        return new SlideViewerReady(viewer);
    }

    private ImageViewerReady ShowImage(ImageViewerViewModel viewer)
    {
        _open.Add(viewer);
        viewer.Start();
        return new ImageViewerReady(viewer);
    }

    /// <summary>
    /// Closes every viewer holding objects of <paramref name="moduleId"/> (its viewer, or the provider of the file or of
    /// an archive it is in) and waits until each has let go, before that module is unloaded (docs/adr/0035 §7).
    /// </summary>
    public async Task CloseFromAsync(string moduleId)
    {
        var closing = new List<Task>();
        foreach (IOpenViewer viewer in _open.ToArray())
        {
            if (viewer.DependsOn(moduleId))
            {
                viewer.RequestClose();
                closing.Add(viewer.CloseAsync());
            }
        }

        await Task.WhenAll(closing);
    }
}
