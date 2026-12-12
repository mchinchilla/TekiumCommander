using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.Operations;
using Tekium.Commander.App.Plugins;
using Tekium.Commander.App.Startup;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Core.Paths;
using Tekium.Commander.Core.Search;
using Tekium.Commander.Core.Settings;

namespace Tekium.Commander.App.Views;

/// <summary>
/// Window-level keyboard map, handled in the tunnel phase so Tab reaches us before Avalonia's focus navigation.
/// Tab, Enter, Backspace, Alt+Left/Right, PageUp/PageDown, Home/End, F10; marking with Insert, Shift+Up/Down and Space (docs/adr/0014); tabs with
/// Ctrl/Cmd+T, Ctrl/Cmd+W and Ctrl+(Shift+)Tab (docs/adr/0041).
/// Shortcuts are never translated (invariant 11).
/// </summary>
internal sealed partial class MainWindow : Window
{
    private readonly MainWindowViewModel? _viewModel;
    private readonly StartupOptions? _options;
    private readonly AppPlugins? _plugins;
    private readonly WindowPrompts? _prompts;
    private bool _closeConfirmed;
    private bool _closeAsked;
    private readonly List<TextBlock> _toolbarLabels = [];
    private double _toolbarFullWidth;
    private double[] _toolbarLabelWidths = [];

    /// <summary>Required by the XAML compiler and the previewer. The app always uses the injected constructor.</summary>
    public MainWindow()
    {
        InitializeComponent();
        LaunchFile = LaunchWithSystemAsync;
    }

    /// <param name="viewModel">The window's view model.</param>
    /// <param name="options">What the host decided at startup.</param>
    /// <param name="plugins">Plugins to load once both panels are shown; none in tests.</param>
    public MainWindow(MainWindowViewModel viewModel, StartupOptions options, AppPlugins? plugins = null)
        : this()
    {
        _viewModel = viewModel;
        _options = options;
        _plugins = plugins;
        DataContext = viewModel;
        _prompts = new WindowPrompts(this, viewModel.Format) { Asking = viewModel.QuestionOpen };
        viewModel.Operations.Prompts = _prompts;
        viewModel.Operations.OpenDiff = OpenDiffAsync;
        AddHandler(KeyDownEvent, OnKeyDownTunnel, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, OnTextInputTunnel, RoutingStrategies.Tunnel);
        LeftPanel.Activated += (_, _) => viewModel.Activate(viewModel.Left);
        RightPanel.Activated += (_, _) => viewModel.Activate(viewModel.Right);
        LeftPanel.OpenRequested += async (_, _) => await OpenAsync(viewModel.Left);
        RightPanel.OpenRequested += async (_, _) => await OpenAsync(viewModel.Right);
        // The saved tabs around the panels on screen, listing nothing (docs/adr/0041); kept again on closing.
        viewModel.RestoreTabs(options.Tabs);
        foreach (ItemsControl strip in (ReadOnlySpan<ItemsControl>)[LeftTabStrip, RightTabStrip])
        {
            strip.AddHandler(Button.ClickEvent, OnTabClick);
            strip.AddHandler(PointerReleasedEvent, OnTabPointerReleased, RoutingStrategies.Tunnel);
        }

        // Where it was when the app last closed, before it is first shown (docs/adr/0045).
        Restore(viewModel.Settings.Window);

        // A measurement run (TEKIUM_EXIT_AFTER_FIRST_RENDER) leaves the user's tabs and window as they were.
        if (!options.Trace.ExitAfterFirstRender)
        {
            Closed += (_, _) => viewModel.SaveSession();
        }
        QuitButton.Click += (_, _) => Close();
        ViewButton.Click += async (_, _) => await ViewAsync();
        SettingsButton.Click += async (_, _) => await OpenSettingsAsync();
        viewModel.ShowConnections = OpenConnectionsAsync;
        viewModel.ShowSearch = OpenSearch;
        SearchKey.Text = OperatingSystem.IsMacOS() ? "⌥F7" : "Alt+F7";
        ApplyLook(viewModel.Settings.Appearance, initial: true);
        // The toolbar itself after the first frame (OnOpened): here only the menu's wording.
        ToolbarToggleItem.Header = viewModel.Settings.ToolbarVisible ? viewModel.Strings.ToolbarMenuHide : viewModel.Strings.ToolbarMenuShow;
        viewModel.Strings.LanguageChanged += (_, _) => BuildToolbar();
        ToolbarToggleItem.Click += (_, _) => viewModel.Settings.ToolbarVisible = !viewModel.Settings.ToolbarVisible;
        ToolbarCustomizeItem.Click += async (_, _) => await OpenSettingsAsync();
        WireFavorites(viewModel);
        WireDragDrop();
        viewModel.Settings.PropertyChanged += OnSettingsChanged;
        Opened += OnOpened;
        Closing += OnClosing;
        Activated += OnActivated;
    }

    private SettingsWindow? _settingsWindow;

    private FilePanel ActiveView => ReferenceEquals(_viewModel?.Active, _viewModel?.Right) ? RightPanel : LeftPanel;

    private async void OnOpened(object? sender, EventArgs e)
    {
        Opened -= OnOpened;
        if (_viewModel is null || _options is null || _prompts is null)
        {
            return;
        }

        // Modules ask through the window only once it is shown, and stop when it closes: a question then is declined.
        PromptRelay modulePrompts = _viewModel.Operations.ModulePrompts;
        modulePrompts.Attach(_prompts);
        Closed += (_, _) => modulePrompts.Detach(_prompts);

        // One panel at a time: listing both at once makes them compete for the cores, and the first frame waits for
        // the slower one. The left panel renders first; the right one fills in right after.
        // A saved folder that is gone opens at its nearest parent; nothing is asked of the disk before this.
        await _viewModel.Left.OpenNearestAsync(_options.InitialPath);
        LeftPanel.FocusRows();
        await FirstRenderProbe.FirstFrameAsync(this, _options, _viewModel.Left, _viewModel.Strings);
        // Shown, it cost ~9 ms of the first frame; now it fills a strip that already has its height (docs/adr/0033).
        BuildToolbar();
        TopGrid.LayoutUpdated += (_, _) => FitToolbar();
        // A names-first look is still completing: reads of one directory serialize in the kernel, so the right panel
        // would only queue behind it and slow it down (docs/adr/0012).
        await _viewModel.Left.Completed;
        await _viewModel.Right.OpenNearestAsync(_options.Tabs.Right.First);
        await _viewModel.Right.Completed;
        // Plugins only now: their code never delays the first frame. Until they are in, Enter on an archive does
        // nothing, as on any file (docs/adr/0018).
        if (_plugins is not null)
        {
            await FirstRenderProbe.MeasurePluginsAsync(_options, _plugins);
        }

        // A tab on screen inside an archive or on a server showed a local folder until now (docs/adr/0041).
        await _viewModel.ResumeTabsAsync(_options.Tabs);

        await FirstRenderProbe.MeasureNavigationAsync(this, _options, _viewModel.Left);
        await FirstRenderProbe.MeasureArchiveAsync(this, _options, _viewModel.Right);
        FirstRenderProbe.ExitIfAsked(_options);
        Dispatcher.UIThread.Post(_viewModel.LoadLanguages, DispatcherPriority.Background);
        // Last of all, and only if due: the network is never on the way to the first frame (docs/adr/0032).
        if (_viewModel.Updates is { } updates)
        {
            await updates.StartAutomaticAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// The system granted or withdrew the material: the layers follow what it grants, not what was asked. A new size or
    /// state is where the window is now (docs/adr/0045).
    /// </summary>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ActualTransparencyLevelProperty && _viewModel is not null)
        {
            WindowMaterial material = _viewModel.Settings.Appearance.Material;
            _viewModel.Settings.MaterialRefused = WindowLook.ApplyLayers(this, material);
        }
        else if (change.Property == ClientSizeProperty || change.Property == WindowStateProperty)
        {
            NotePlacementSoon();
        }
    }

    /// <summary>
    /// The saved place, if a screen still shows enough of its top edge to grab it: a monitor unplugged since would
    /// otherwise open the window where no one can reach it. Never smaller than the window allows.
    /// </summary>
    private void Restore(WindowPlacement? placement)
    {
        PositionChanged += (_, _) => NotePlacementSoon();
        if (placement is null || Screens is not { } screens)
        {
            return;
        }

        double width = Math.Max(placement.Width, MinWidth);
        double height = Math.Max(placement.Height, MinHeight);
        bool reachable = false;
        foreach (Screen screen in screens.All)
        {
            // The title strip: as wide as the window, as tall as a title bar, in that screen's pixels.
            var strip = new PixelRect(placement.X, placement.Y, (int)(width * screen.Scaling), (int)(TitleStripHeight * screen.Scaling));
            PixelRect seen = strip.Intersect(screen.WorkingArea);
            if (seen.Width >= MinReachable * screen.Scaling && seen.Height > 0)
            {
                reachable = true;
                break;
            }
        }

        if (!reachable)
        {
            return;
        }

        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(placement.X, placement.Y);
        Width = width;
        Height = height;
        if (placement.Maximized)
        {
            WindowState = WindowState.Maximized;
        }

        _viewModel?.Placement = placement with { Width = width, Height = height };
    }

    /// <summary>How much of the title strip must be on a screen, in units, for the saved place to be used.</summary>
    private const double MinReachable = 120;

    private const double TitleStripHeight = 32;

    private bool _placementPending;

    /// <summary>
    /// After the system has finished: on Windows the window moves to its maximized place before it says it is
    /// maximized, and that place is not the one to go back to.
    /// </summary>
    private void NotePlacementSoon()
    {
        if (_placementPending || _viewModel is null)
        {
            return;
        }

        _placementPending = true;
        Dispatcher.UIThread.Post(NotePlacement, DispatcherPriority.Background);
    }

    private void NotePlacement()
    {
        _placementPending = false;
        if (_viewModel is null || !IsVisible)
        {
            return;
        }

        switch (WindowState)
        {
            case WindowState.Normal:
                _viewModel.Placement = new WindowPlacement(Position.X, Position.Y, ClientSize.Width, ClientSize.Height, Maximized: false);
                break;
            // The normal place stays as it was: leaving maximized goes back to it.
            case WindowState.Maximized or WindowState.FullScreen when _viewModel.Placement is { } normal:
                _viewModel.Placement = normal with { Maximized = true };
                break;
            // Minimized is never kept: the app would reopen hidden.
            default:
                break;
        }
    }

    /// <summary>
    /// Back from a question or Settings, or from another app: if the keyboard is nowhere in this window (the panels
    /// leave it alone while something is open over them), the cursor row takes it.
    /// </summary>
    private void OnActivated(object? sender, EventArgs e)
    {
        foreach (Window owned in OwnedWindows)
        {
            if (owned.IsVisible)
            {
                return;
            }
        }

        // A row that is not the cursor's is a container left over from before a refresh: arrows would go nowhere.
        // The cursor row keeps it as is, so coming back from another app never scrolls the list.
        object? focused = FocusManager?.GetFocusedElement();
        bool kept = focused is Control control && GetTopLevel(control) == this
            && (control is TextBox || control is ListBoxItem { IsSelected: true });
        if (!kept)
        {
            ActiveView.FocusRows();
        }
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.Appearance) && _viewModel is not null)
        {
            ApplyLook(_viewModel.Settings.Appearance, initial: false);
        }
        else if (e.PropertyName == nameof(SettingsViewModel.Toolbar))
        {
            BuildToolbar();
        }
    }

    /// <summary>
    /// The toolbar as Settings has it (docs/adr/0033). Hidden, nothing is built: no control, no glyph, no cost. Shown,
    /// its buttons in their fixed order, a hairline between navigation, operations, archives and undo. Buttons never take the
    /// keyboard: after a click it stays on the rows, as with the function keys.
    /// </summary>
    private void BuildToolbar()
    {
        if (_viewModel is null)
        {
            return;
        }

        ToolbarSettings toolbar = _viewModel.Settings.Toolbar;
        ToolbarToggleItem.Header = toolbar.Visible ? _viewModel.Strings.ToolbarMenuHide : _viewModel.Strings.ToolbarMenuShow;
        ToolbarPanel.Children.Clear();
        _toolbarLabels.Clear();
        _toolbarFullWidth = 0;
        ToolbarPanel.IsVisible = toolbar.Visible && toolbar.Buttons != ToolbarButtons.None;
        if (!ToolbarPanel.IsVisible)
        {
            return;
        }

        bool mac = OperatingSystem.IsMacOS();
        AddGroup(toolbar, [
            (ToolbarButtons.Back, "TcBackGlyph", _viewModel.BackCommand, mac ? "⌥←" : "Alt+←"),
            (ToolbarButtons.Forward, "TcForwardGlyph", _viewModel.ForwardCommand, mac ? "⌥→" : "Alt+→"),
            (ToolbarButtons.Up, "TcParentGlyph", _viewModel.UpCommand, mac ? "⌫" : "Backspace"),
            (ToolbarButtons.Refresh, "TcRefreshGlyph", _viewModel.RefreshCommand, mac ? "⌘R" : "Ctrl+R"),
            (ToolbarButtons.Connections, "TcConnectionsGlyph", _viewModel.ConnectionsCommand, mac ? "⌘F" : "Ctrl+F"),
            (ToolbarButtons.Search, "TcSearchGlyph", _viewModel.FindFilesCommand, mac ? "⌥F7" : "Alt+F7"),
        ]);
        AddGroup(toolbar, [
            (ToolbarButtons.Copy, "TcCopyGlyph", _viewModel.CopyCommand, "F5"),
            (ToolbarButtons.Move, "TcMoveGlyph", _viewModel.MoveCommand, "F6"),
            (ToolbarButtons.Rename, "TcRenameGlyph", _viewModel.RenameCommand, mac ? "⇧F6" : "Shift+F6"),
            (ToolbarButtons.NewFolder, "TcNewFolderGlyph", _viewModel.NewFolderCommand, "F7"),
            (ToolbarButtons.Delete, "TcDeleteGlyph", _viewModel.DeleteCommand, DeleteKeys.TrashShortcut(mac)),
        ]);
        AddGroup(toolbar, [
            (ToolbarButtons.Pack, "TcPackGlyph", _viewModel.PackCommand, mac ? "⌥F5" : "Alt+F5"),
            (ToolbarButtons.Unpack, "TcUnpackGlyph", _viewModel.UnpackCommand, mac ? "⌥F9" : "Alt+F9"),
            (ToolbarButtons.TestArchives, "TcTestArchivesGlyph", _viewModel.TestArchivesCommand, mac ? "⌥⇧F9" : "Alt+Shift+F9"),
        ]);
        AddGroup(toolbar, [(ToolbarButtons.CompareContent, "TcCompareContentGlyph", _viewModel.CompareContentCommand, mac ? "⌘⇧D" : "Ctrl+Shift+D")]);
        AddGroup(toolbar, [(ToolbarButtons.Undo, "TcUndoGlyph", _viewModel.UndoCommand, mac ? "⌘Z" : "Ctrl+Z")]);
    }

    /// <summary>
    /// After each layout pass: labels go from the last button back until the toolbar fits beside the view options, and
    /// come back with the room (docs/adr/0044). Widths are taken once per build, while every label shows; the tooltips
    /// keep every name.
    /// </summary>
    private void FitToolbar()
    {
        int count = _toolbarLabels.Count;
        if (count == 0)
        {
            return;
        }

        if (_toolbarFullWidth == 0)
        {
            foreach (TextBlock label in _toolbarLabels)
            {
                if (!label.IsVisible || label.DesiredSize.Width == 0)
                {
                    return;   // not measured yet
                }
            }

            double width = ToolbarPanel.Spacing * (ToolbarPanel.Children.Count - 1);
            foreach (Control child in ToolbarPanel.Children)
            {
                width += child.DesiredSize.Width;
            }

            _toolbarFullWidth = width;
            _toolbarLabelWidths = new double[count];
            for (int i = 0; i < count; i++)
            {
                // The text and the gap before it, from the icon.
                _toolbarLabelWidths[i] = _toolbarLabels[i].DesiredSize.Width + ((StackPanel)_toolbarLabels[i].Parent!).Spacing;
            }
        }

        double room = TopGrid.Bounds.Width - ViewOptions.Bounds.Width - TopGrid.ColumnSpacing;
        double needed = _toolbarFullWidth;
        int shown = count;
        while (shown > 0 && needed > room)
        {
            shown--;
            needed -= _toolbarLabelWidths[shown];
        }

        for (int i = 0; i < count; i++)
        {
            bool visible = i < shown;
            if (_toolbarLabels[i].IsVisible != visible)
            {
                _toolbarLabels[i].IsVisible = visible;
            }
        }
    }

    private void AddGroup(ToolbarSettings toolbar, (ToolbarButtons Button, string Glyph, IAsyncRelayCommand Command, string Shortcut)[] group)
    {
        bool separated = ToolbarPanel.Children.Count == 0;
        foreach ((ToolbarButtons button, string glyph, IAsyncRelayCommand command, string shortcut) in group)
        {
            if (!toolbar.Buttons.HasFlag(button))
            {
                continue;
            }

            if (!separated)
            {
                ToolbarPanel.Children.Add(new Border { Classes = { "tool-separator" } });
                separated = true;
            }

            ToolbarPanel.Children.Add(ToolButton(button, glyph, command, shortcut, toolbar.Labels));
        }
    }

    private Button ToolButton(ToolbarButtons button, string glyph, IAsyncRelayCommand command, string shortcut, bool labels)
    {
        string label = ToolbarButtonOption.LabelOf(button, _viewModel!.Strings);
        var content = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6 };
        content.Children.Add(new PathIcon { Data = (Avalonia.Media.Geometry)this.FindResource(glyph)! });
        if (labels)
        {
            var text = new TextBlock { Text = label, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            content.Children.Add(text);
            _toolbarLabels.Add(text);
        }

        var tool = new Button { Classes = { "tool" }, Content = content, Name = "Tool" + button };
        ToolTip.SetTip(tool, _viewModel.Strings.ToolbarTip(label, shortcut));
        // As the key does: run, wait for it (a question it asks keeps the keyboard meanwhile), then back to the rows.
        tool.Click += async (_, e) =>
        {
            e.Handled = true;
            if (command.IsRunning)
            {
                return;
            }

            await command.ExecuteAsync(null);
            ActiveView.FocusRows();
        };
        if (button == ToolbarButtons.Undo)
        {
            // Greyed while there is nothing to undo; the handler goes with the button when the toolbar is rebuilt.
            OperationsViewModel operations = _viewModel.Operations;
            tool.IsEnabled = operations.CanUndo;
            PropertyChangedEventHandler follow = (_, change) =>
            {
                if (change.PropertyName == nameof(OperationsViewModel.CanUndo))
                {
                    tool.IsEnabled = operations.CanUndo;
                }
            };
            operations.PropertyChanged += follow;
            tool.DetachedFromVisualTree += (_, _) => operations.PropertyChanged -= follow;
        }

        return tool;
    }

    /// <summary>
    /// Shape on this window and on Settings if open; dialogs copy it when shown. The material only on this window, and
    /// at startup only when it is not the default: a solid window asks the system for nothing (docs/adr/0028).
    /// </summary>
    private void ApplyLook(AppearanceSettings look, bool initial)
    {
        WindowLook.ApplyShape(this, look);
        if (_settingsWindow is not null)
        {
            WindowLook.ApplyShape(_settingsWindow, look);
        }

        if ((!initial || look.Material != WindowMaterial.Solid) && _viewModel is not null)
        {
            _viewModel.Settings.MaterialRefused = WindowLook.RequestMaterial(this, look.Material);
        }
    }

    /// <summary>
    /// F3: the file under the cursor in the viewer that recognizes it, in a window of its own; or why it cannot be shown
    /// (docs/adr/0035). On a folder or "..", nothing.
    /// </summary>
    /// <summary>
    /// Hands a local file to the application the system associates with it; false when the system could not. The
    /// platform's launcher by default; tests replace it.
    /// </summary>
    internal Func<string, Task<bool>> LaunchFile { get; set; }

    /// <summary>
    /// Enter or a double click (docs/adr/0048): a local file that is not an archive opens in its application; anything
    /// else the panel opens itself (a folder, "..", an archive). While the plugins load, no file opens (docs/adr/0018).
    /// </summary>
    private async Task OpenAsync(PanelViewModel panel)
    {
        // Before the plugins are in, an archive's name matches no format yet: it is not handed to the system as a file.
        if (_plugins is { Loaded.IsCompleted: false } || panel.LaunchableFile() is not { } file)
        {
            await panel.OpenSelectedAsync();
            return;
        }

        panel.EndTypeAhead();
        if (!await LaunchFile(file.Path) && _viewModel?.Operations.Prompts is { } prompts)
        {
            await prompts.ShowReportAsync([_viewModel.Strings.RefuseOpenFailed(VfsPaths.Display(file))]);
            ActiveView.FocusRows();
        }
    }

    private Task<bool> LaunchWithSystemAsync(string path) => Launcher.LaunchFileInfoAsync(new FileInfo(path));

    private async Task ViewAsync()
    {
        if (_viewModel is null)
        {
            return;
        }

        PanelViewModel active = _viewModel.Active;
        active.EndTypeAhead();
        if (active.CursorFile() is { } file)
        {
            await ViewFileAsync(file);
        }
    }

    /// <summary>
    /// Opens <paramref name="file"/> in the viewer its format calls for: F3, in a panel or in Find files. From Find
    /// files with a text, the viewer opens on that text's first match, its find bar holding it (docs/adr/0061).
    /// </summary>
    private async Task ViewFileAsync(VfsPath file, ContentQuery? find = null)
    {
        if (_viewModel?.Viewers is not { } viewers || _prompts is null)
        {
            return;
        }

        switch (await viewers.OpenAsync(file))
        {
            case TextViewerReady text:
                var textWindow = new ViewerWindow(text.Viewer) { FlowDirection = FlowDirection };
                WindowLook.CopyShape(this, textWindow);
                textWindow.Show(this);
                if (find is { } inText)
                {
                    text.Viewer.Find.Use(inText);
                    text.Viewer.Find.Request(forward: true);
                }

                break;
            case PageViewerReady pages:
                var pagesWindow = new PageViewerWindow(pages.Viewer) { FlowDirection = FlowDirection };
                WindowLook.CopyShape(this, pagesWindow);
                pagesWindow.Show(this);
                break;
            case RichTextViewerReady rich:
                var richWindow = new RichTextViewerWindow(rich.Viewer) { FlowDirection = FlowDirection };
                WindowLook.CopyShape(this, richWindow);
                richWindow.Show(this);
                if (find is { } inRich)
                {
                    rich.Viewer.Find.Use(inRich);
                    rich.Viewer.Find.Request(forward: true);
                }

                break;
            case SheetViewerReady sheets:
                var sheetWindow = new SheetViewerWindow(sheets.Viewer) { FlowDirection = FlowDirection };
                WindowLook.CopyShape(this, sheetWindow);
                sheetWindow.Show(this);
                break;
            case SlideViewerReady slides:
                var slideWindow = new SlideViewerWindow(slides.Viewer) { FlowDirection = FlowDirection };
                WindowLook.CopyShape(this, slideWindow);
                slideWindow.Show(this);
                break;
            case ImageViewerReady image:
                var imageWindow = new ImageViewerWindow(image.Viewer) { FlowDirection = FlowDirection };
                WindowLook.CopyShape(this, imageWindow);
                imageWindow.Show(this);
                break;
            case ViewerProblem problem:
                await _prompts.ShowViewProblemAsync(problem.Message);
                ActiveView.FocusRows();
                break;
            case ViewerNothing:
                break;
        }
    }

    /// <summary>Two files that differ, side by side (docs/adr/0064); false when either is not text.</summary>
    private async Task<bool> OpenDiffAsync(VfsPath left, VfsPath right)
    {
        if (_viewModel?.Viewers is not { } viewers || await viewers.OpenDiffAsync(left, right) is not { } diff)
        {
            return false;
        }

        var window = new DiffViewerWindow(diff) { FlowDirection = FlowDirection };
        WindowLook.CopyShape(this, window);
        window.Show(this);
        return true;
    }

    /// <summary>Settings over the window; the cursor row has the keyboard again once it closes.</summary>
    private ConnectionsWindow? _connectionsWindow;

    /// <summary>
    /// The connections window (docs/adr/0052), over the main one. Connect closes it and opens the server in the active
    /// panel, as typing its address would: what goes wrong shows there.
    /// </summary>
    private async Task OpenConnectionsAsync()
    {
        if (_viewModel is null || _connectionsWindow is not null)
        {
            return;
        }

        _viewModel.Active.EndTypeAhead();
        var connections = new ConnectionsViewModel(_viewModel.Strings, _viewModel.Settings, _viewModel.Active.Catalog, Environment.UserName, _viewModel.OpenConnections);
        var window = new ConnectionsWindow(connections) { FlowDirection = FlowDirection };
        WindowLook.ApplyShape(window, _viewModel.Settings.Appearance);
        _connectionsWindow = window;
        VfsPath? chosen = null;
        connections.ConnectRequested += (_, location) =>
        {
            chosen = location;
            window.Close();
        };
        await window.ShowDialog(this);
        connections.Detach();
        _connectionsWindow = null;
        ActiveView.FocusRows();
        if (chosen is { } location)
        {
            await _viewModel.Active.LoadAsync(location);
            ActiveView.FocusRows();
        }
    }

    private async Task OpenSettingsAsync()
    {
        if (_viewModel is null || _settingsWindow is not null)
        {
            return;
        }

        _viewModel.Active.EndTypeAhead();
        var window = new SettingsWindow(_viewModel.Settings, _viewModel.Updates) { FlowDirection = FlowDirection };
        WindowLook.ApplyShape(window, _viewModel.Settings.Appearance);
        _settingsWindow = window;
        await window.ShowDialog(this);
        _settingsWindow = null;
        ActiveView.FocusRows();
    }

    /// <summary>
    /// Closing while an operation runs asks first; on yes, everything is cancelled and the window closes once it has
    /// stopped, so no file is left half-written (docs/adr/0014).
    /// </summary>
    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_viewModel is null || _closeConfirmed || !_viewModel.Operations.IsBusy)
        {
            return;
        }

        e.Cancel = true;
        if (_closeAsked)
        {
            return;   // already asking, or already waiting for the operation to stop
        }

        _closeAsked = true;
        bool close = await _viewModel.Operations.ConfirmCloseAsync();
        _closeAsked = false;
        if (close)
        {
            _closeConfirmed = true;
            Close();
        }
    }

    /// <summary>
    /// Printable text typed anywhere but a text box goes to the active panel's search (docs/adr/0026). Text, not keys:
    /// it arrives composed (dead keys, Option combinations, input methods) and in the keyboard's own layout.
    /// </summary>
    private async void OnTextInputTunnel(object? sender, TextInputEventArgs e)
    {
        if (_viewModel is null || e.Source is TextBox || string.IsNullOrEmpty(e.Text))
        {
            return;
        }

        // + and − mark and unmark by pattern, * inverts (docs/adr/0050): the character, not the key, so it works on
        // every layout and on the numeric keypad. While typing ahead they are part of the name, as Space is.
        if (e.Text == "*" && !_viewModel.Active.IsTypingAhead)
        {
            e.Handled = true;
            _viewModel.Active.InvertMarks();
            ActiveView.FocusRows();
            return;
        }

        if (e.Text is "+" or "-" && !_viewModel.Active.IsTypingAhead)
        {
            e.Handled = true;
            await _viewModel.MarkByPatternAsync(mark: e.Text == "+");
            ActiveView.FocusRows();
            return;
        }

        if (_viewModel.Active.TypeAhead(e.Text))
        {
            e.Handled = true;
            ActiveView.FocusRows();
        }
    }

    /// <summary>A click on a tab shows it and makes its side the active one (docs/adr/0041).</summary>
    private async void OnTabClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is null || e.Source is not Control { DataContext: PanelViewModel tab } source)
        {
            return;
        }

        e.Handled = true;
        // The tab's own close button; a side's last tab stays (its strip is hidden then anyway).
        if (source.Classes.Contains("tabclose"))
        {
            await _viewModel.CloseTabAsync(tab);
        }
        else
        {
            await _viewModel.SelectTabAsync(tab);
        }

        ActiveView.FocusRows();
    }

    /// <summary>A middle click on a tab closes it, as in browsers; a side's last tab stays.</summary>
    private async void OnTabPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_viewModel is null || e.InitialPressMouseButton != MouseButton.Middle || e.Source is not Control { DataContext: PanelViewModel tab })
        {
            return;
        }

        e.Handled = true;
        await _viewModel.CloseTabAsync(tab);
        ActiveView.FocusRows();
    }

    private async void OnKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        bool inTextBox = e.Source is TextBox;
        PanelViewModel active = _viewModel.Active;
        switch (e.Key)
        {
            case Key.Tab when e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift:
                e.Handled = true;
                active.EndTypeAhead();
                _viewModel.SwitchPanel();
                ActiveView.FocusRows();
                break;
            // Every folder's size, as in Total Commander (docs/adr/0057); Option+Shift+Enter on a Mac keyboard.
            case Key.Enter when !inTextBox && e.KeyModifiers == (KeyModifiers.Alt | KeyModifiers.Shift):
                e.Handled = true;
                active.MeasureAllFolders();
                break;
            case Key.Enter when !inTextBox && e.KeyModifiers == KeyModifiers.None:
                e.Handled = true;
                await OpenAsync(active);
                break;
            // While typing ahead Backspace edits the typed text; otherwise it goes up (docs/adr/0026).
            case Key.Back when !inTextBox && e.KeyModifiers == KeyModifiers.None:
                e.Handled = true;
                if (active.TypeAheadBackspace())
                {
                    ActiveView.FocusRows();
                    break;
                }

                await active.UpAsync();
                break;
            case Key.Escape when !inTextBox && e.KeyModifiers == KeyModifiers.None && active.TypedText.Length > 0:
                e.Handled = true;
                active.EndTypeAhead();
                break;
            // In a text box Alt+arrows move by word (macOS); history only from the rows.
            case Key.Left when !inTextBox && e.KeyModifiers == KeyModifiers.Alt:
                e.Handled = true;
                await active.BackAsync();
                break;
            case Key.Right when !inTextBox && e.KeyModifiers == KeyModifiers.Alt:
                e.Handled = true;
                await active.ForwardAsync();
                break;
            // Marking (docs/adr/0014). Insert as in other commanders; Shift+arrows too, since Mac keyboards lack Insert.
            case Key.Insert when !inTextBox && e.KeyModifiers == KeyModifiers.None:
            case Key.Down when !inTextBox && e.KeyModifiers == KeyModifiers.Shift:
                e.Handled = true;
                active.ToggleMarkAndMove(1);
                ActiveView.FocusRows();
                break;
            case Key.Up when !inTextBox && e.KeyModifiers == KeyModifiers.Shift:
                e.Handled = true;
                active.ToggleMarkAndMove(-1);
                ActiveView.FocusRows();
                break;
            // Every shown entry (docs/adr/0050): Ctrl+A, or Cmd+A on macOS. In a text box it selects the text instead.
            case Key.A when !inTextBox && e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta:
                e.Handled = true;
                active.MarkAll();
                ActiveView.FocusRows();
                break;
            // The cursor moves with the page, not only the view (left to the list, only the view scrolled).
            case Key.PageDown when !inTextBox && e.KeyModifiers == KeyModifiers.None:
                e.Handled = true;
                ActiveView.MoveCursor(1);
                break;
            case Key.PageUp when !inTextBox && e.KeyModifiers == KeyModifiers.None:
                e.Handled = true;
                ActiveView.MoveCursor(-1);
                break;
            case Key.Home when !inTextBox && e.KeyModifiers == KeyModifiers.None:
                e.Handled = true;
                ActiveView.MoveCursor(int.MinValue);
                break;
            case Key.End when !inTextBox && e.KeyModifiers == KeyModifiers.None:
                e.Handled = true;
                ActiveView.MoveCursor(int.MaxValue);
                break;
            // While typing ahead a space is part of the name: left unhandled, it arrives as text (docs/adr/0026).
            // Space marks and, on a folder, measures it, as in Total Commander; Insert only marks (docs/adr/0057).
            case Key.Space when !inTextBox && e.KeyModifiers == KeyModifiers.None && !active.IsTypingAhead:
                e.Handled = true;
                active.MarkAndMeasure();
                break;
            // The file under the cursor in its viewer (docs/adr/0035).
            case Key.F3 when !inTextBox && e.KeyModifiers == KeyModifiers.None:
                e.Handled = true;
                await ViewAsync();
                break;
            // Operations (docs/adr/0013). Each asks first, so none acts on a key typed in a text box.
            case Key.F5 when !inTextBox && e.KeyModifiers == KeyModifiers.None:
                e.Handled = true;
                await _viewModel.Copy();
                ActiveView.FocusRows();
                break;
            // Packers (docs/adr/0042), Total Commander's keys. Some Linux desktops take Alt+F-keys for themselves.
            case Key.F5 when !inTextBox && e.KeyModifiers == KeyModifiers.Alt:
                e.Handled = true;
                await _viewModel.Pack();
                ActiveView.FocusRows();
                break;
            case Key.F9 when !inTextBox && e.KeyModifiers == KeyModifiers.Alt:
                e.Handled = true;
                await _viewModel.Unpack();
                ActiveView.FocusRows();
                break;
            case Key.F9 when !inTextBox && e.KeyModifiers == (KeyModifiers.Alt | KeyModifiers.Shift):
                e.Handled = true;
                await _viewModel.TestArchives();
                ActiveView.FocusRows();
                break;
            case Key.F6 when !inTextBox && e.KeyModifiers == KeyModifiers.None:
                e.Handled = true;
                await _viewModel.Move();
                ActiveView.FocusRows();
                break;
            // Total Commander's key: F6 moves to the other panel, Shift+F6 renames in place (docs/adr/0053). F2 too, the
            // rename key of Windows Explorer and Linux file managers.
            case Key.F6 when !inTextBox && e.KeyModifiers == KeyModifiers.Shift:
            case Key.F2 when !inTextBox && e.KeyModifiers == KeyModifiers.None:
                e.Handled = true;
                await _viewModel.Rename();
                ActiveView.FocusRows();
                break;
            // Compare folders, Total Commander's key (docs/adr/0063): marks what differs in both panels.
            case Key.F2 when !inTextBox && e.KeyModifiers == KeyModifiers.Shift:
                e.Handled = true;
                await _viewModel.CompareFolders();
                ActiveView.FocusRows();
                break;
            // By content, with Alt as Alt+Shift+F9 tests archives: the pairs of the same size are read (docs/adr/0063 §6).
            case Key.F2 when !inTextBox && e.KeyModifiers == (KeyModifiers.Alt | KeyModifiers.Shift):
                e.Handled = true;
                await _viewModel.CompareFoldersByContent();
                ActiveView.FocusRows();
                break;
            // Find files, as Total Commander's Alt+F7; Option+F7 on macOS (docs/adr/0059).
            case Key.F7 when e.KeyModifiers == KeyModifiers.Alt:
                e.Handled = true;
                OpenSearch();
                break;
            case Key.F7 when !inTextBox && e.KeyModifiers == KeyModifiers.None:
                e.Handled = true;
                await _viewModel.NewFolder();
                ActiveView.FocusRows();
                break;
            // F8 and Shift+F8 everywhere; Delete and Shift+Delete on Windows and Linux; ⌘⌫ and ⌘⌥⌫ on macOS (docs/adr/0055).
            case Key.F8 or Key.Delete or Key.Back when !inTextBox && DeleteKeys.Of(e.Key, e.KeyModifiers, OperatingSystem.IsMacOS()) is { } kind:
                e.Handled = true;
                await (kind == DeleteKind.Permanent ? _viewModel.DeletePermanently() : _viewModel.Delete());
                ActiveView.FocusRows();
                break;
            // Ctrl+Z, or Cmd+Z on macOS. In a text box it undoes typing instead.
            case Key.Z when !inTextBox && e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta:
                e.Handled = true;
                await _viewModel.Undo();
                ActiveView.FocusRows();
                break;
            // Tabs (docs/adr/0041): Ctrl+T and Ctrl+W, or Cmd on macOS; Ctrl+Tab on every system, since Cmd+Tab is macOS's.
            case Key.T when !inTextBox && e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta:
                e.Handled = true;
                await _viewModel.NewTabAsync();
                ActiveView.FocusRows();
                break;
            case Key.W when !inTextBox && e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta:
                e.Handled = true;
                await _viewModel.CloseTabAsync();
                ActiveView.FocusRows();
                break;
            case Key.Tab when e.KeyModifiers is KeyModifiers.Control or (KeyModifiers.Control | KeyModifiers.Shift):
                e.Handled = true;
                await _viewModel.StepTabAsync(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
                ActiveView.FocusRows();
                break;
            // Reads the folder again: Ctrl+R, or Cmd+R on macOS (docs/adr/0033).
            case Key.R when !inTextBox && e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta:
                e.Handled = true;
                await _viewModel.Refresh();
                ActiveView.FocusRows();
                break;
            // The favorites as a menu, bar or not: Ctrl+D as Total Commander's hotlist, Cmd+D on macOS (docs/adr/0056).
            case Key.D when !inTextBox && e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta:
                e.Handled = true;
                ShowFavoritesMenu();
                break;
            // Compare by content (docs/adr/0062): no Total Commander key was found for it; D as in diff, with Shift beside the favorites' Ctrl+D.
            case Key.D when !inTextBox && e.KeyModifiers is (KeyModifiers.Control | KeyModifiers.Shift) or (KeyModifiers.Meta | KeyModifiers.Shift):
                e.Handled = true;
                await _viewModel.CompareContent();
                ActiveView.FocusRows();
                break;
            // The saved servers: Ctrl+F as in Total Commander, Cmd+F on macOS (docs/adr/0052).
            case Key.F when !inTextBox && e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta:
                e.Handled = true;
                await OpenConnectionsAsync();
                break;
            // Settings: Ctrl+, or Cmd+, on macOS, as most apps there (docs/adr/0028).
            case Key.OemComma when e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta:
                e.Handled = true;
                await OpenSettingsAsync();
                break;
            case Key.F10 when e.KeyModifiers == KeyModifiers.None:
                e.Handled = true;
                Close();
                break;
            default:
                break;
        }
    }
}
