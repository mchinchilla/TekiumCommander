using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using Tekium.Commander.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.Startup;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.Core.Listing;
using Tekium.Commander.Core.Localization;
using Tekium.Commander.Core.Settings;

namespace Tekium.Commander.App.ViewModels;

/// <summary>
/// Two sides of tabs, the panel each shows, the active one, and the window-wide settings: language, direction, hidden
/// files. <see cref="Left"/> and <see cref="Right"/> are the tabs on screen (docs/adr/0041).
/// </summary>
internal sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly LanguageCatalogs _catalogs;

    /// <summary>The last pattern + or − used, offered again (docs/adr/0050); for this session only.</summary>
    private string _markPattern = "*";

    private bool _markFolders;
    private bool _showingSaved;

    public MainWindowViewModel(PanelViewModel left, PanelViewModel right, OperationsViewModel operations, RowFormat format, LanguageCatalogs catalogs, SettingsViewModel settings, UpdatesViewModel? updates = null, ViewersViewModel? viewers = null)
    {
        Settings = settings;
        operations.ExcludeFromPacks = () => settings.PackExclusions;
        Viewers = viewers;
        Updates = updates;
        if (updates is not null)
        {
            // After an update the app opens where the left panel was, when that is on the local disk.
            updates.RestartArguments = () => string.Equals(Left.Path.Scheme, VfsPath.LocalScheme, StringComparison.OrdinalIgnoreCase) && Left.Path.Container is null
                ? [Left.Path.Path]
                : [];
            updates.BeforeRestart = SaveSession;
        }

        Strings strings = format.Strings;
        Format = format;
        LeftTabs = new PanelTabs(left);
        RightTabs = new PanelTabs(right);
        LeftTabs.PropertyChanged += (_, e) => Follow(e, nameof(Left));
        RightTabs.PropertyChanged += (_, e) => Follow(e, nameof(Right));
        Operations = operations;
        operations.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(OperationsViewModel.IsBusy))
            {
                HoldWatches();
            }
        };
        Strings = strings;
        _catalogs = catalogs;
        Active = left;
        left.IsActive = true;
        FlowDirection = DirectionOf(strings.Language);
        strings.LanguageChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(CloseTabTip));
            OnPropertyChanged(nameof(FavoritesHint));
        };
        Favorites = new FavoritesViewModel(settings);
        OpenConnections = new OpenConnectionsViewModel(left.Catalog, LeftTabs, RightTabs, operations, settings, strings);
        ShowHidden = settings.ShowHidden;   // before the left panel starts listing in Main; saving the same value writes nothing
    }

    /// <summary>F3 and the viewer windows open (docs/adr/0035); none in tests that do not need it.</summary>
    public ViewersViewModel? Viewers { get; }

    /// <summary>The app updating itself (docs/adr/0032); none in tests that do not need it.</summary>
    public UpdatesViewModel? Updates { get; }

    /// <summary>The OS UI language: what the first entry of the selector follows (docs/adr/0029).</summary>
    public CultureInfo SystemLanguage { get; init; } = CultureInfo.CurrentUICulture;

    /// <summary>What Settings chose (docs/adr/0028); the windows apply it.</summary>
    public SettingsViewModel Settings { get; }

    /// <summary>The left side's tabs.</summary>
    public PanelTabs LeftTabs { get; }

    /// <summary>The right side's tabs.</summary>
    public PanelTabs RightTabs { get; }

    /// <summary>The left side's tab on screen.</summary>
    public PanelViewModel Left => LeftTabs.Current;

    /// <summary>The right side's tab on screen.</summary>
    public PanelViewModel Right => RightTabs.Current;

    /// <summary>Every tab of both sides, on screen or not.</summary>
    public IEnumerable<PanelViewModel> AllPanels => LeftTabs.Tabs.Concat(RightTabs.Tabs);

    public Strings Strings { get; }

    /// <summary>Sizes and dates as the panels show them; the dialogs use it too.</summary>
    public RowFormat Format { get; }

    /// <summary>F5–F8 and undo, always from the active panel towards the other.</summary>
    public OperationsViewModel Operations { get; }

    [ObservableProperty]
    public partial PanelViewModel Active { get; private set; }

    public PanelViewModel Inactive => ReferenceEquals(Active, Left) ? Right : Left;

    [ObservableProperty]
    public partial FlowDirection FlowDirection { get; private set; }

    /// <summary>Filled after the first frame (<see cref="LoadLanguages"/>): reading lang/ is not on the startup path.</summary>
    public ObservableCollection<LanguageOption> Languages { get; } = [];

    [ObservableProperty]
    public partial LanguageOption? SelectedLanguage { get; set; }

    [ObservableProperty]
    public partial bool ShowHidden { get; set; }

    public void Activate(PanelViewModel panel)
    {
        if (ReferenceEquals(panel, Active))
        {
            return;
        }

        Active.IsActive = false;
        Active = panel;
        panel.IsActive = true;
        OnPropertyChanged(nameof(Inactive));
    }

    [RelayCommand]
    public void SwitchPanel() => Activate(Inactive);

    /// <summary>The side the active panel is on.</summary>
    private PanelTabs ActiveTabs => ReferenceEquals(Active, Left) ? LeftTabs : RightTabs;

    /// <summary>
    /// Ctrl+T (Cmd+T): a tab right after the active one, at the same folder and in the same order, and shown
    /// (docs/adr/0041). Its history starts there. With <paramref name="last"/>, after all the side's tabs.
    /// </summary>
    public async Task NewTabAsync(VfsPath? at = null, bool last = false)
    {
        if (ActiveTabs.Tabs.Count >= TabsCodec.MaxTabsPerSide)
        {
            return;   // as many as settings.json keeps a side
        }

        PanelViewModel from = Active;
        from.EndTypeAhead();
        PanelViewModel tab = from.Twin();
        tab.Defer(at ?? from.Path);   // its place from the start: saved, and shown again, before its listing arrives
        ActiveTabs.Insert(tab, last);
        Show(ActiveTabs, tab);
        SaveTabs();
        await tab.ShowTabAsync();
    }

    /// <summary>
    /// A double click on the free part of a side's strip (docs/adr/0067): that side becomes the active one and gets a
    /// tab after all of its own, where the pointer is, at the folder it shows.
    /// </summary>
    public Task NewLastTabAsync(PanelTabs side)
    {
        ArgumentNullException.ThrowIfNull(side);
        Activate(side.Current);
        return NewTabAsync(last: true);
    }

    /// <summary>
    /// A tab dropped among its side's (docs/adr/0067): it goes before the one now at <paramref name="before"/>. Nothing
    /// is listed, and the tab on screen and the active side stay.
    /// </summary>
    public void MoveTab(PanelViewModel tab, int before)
    {
        ArgumentNullException.ThrowIfNull(tab);
        PanelTabs side = LeftTabs.Tabs.Contains(tab) ? LeftTabs : RightTabs;
        if (side.Move(tab, before))
        {
            SaveTabs();
        }
    }

    /// <summary>Whether <paramref name="tab"/> may go to <paramref name="to"/>, the other side: a side keeps its last tab, and has a cap.</summary>
    public bool CanMoveAcross(PanelViewModel tab, PanelTabs to)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(to);
        PanelTabs from = ReferenceEquals(to, LeftTabs) ? RightTabs : LeftTabs;
        return from.Tabs.Count > 1 && from.Tabs.Contains(tab) && to.Tabs.Count < TabsCodec.MaxTabsPerSide;
    }

    /// <summary>
    /// A tab dropped on the other side (docs/adr/0067): the same panel, with its history, marks and cursor, goes before
    /// the one at <paramref name="before"/> there, shows, and its new side becomes the active one.
    /// </summary>
    public async Task MoveTabAcrossAsync(PanelViewModel tab, PanelTabs to, int before)
    {
        if (!CanMoveAcross(tab, to))
        {
            return;
        }

        PanelTabs from = ReferenceEquals(to, LeftTabs) ? RightTabs : LeftTabs;
        bool shown = ReferenceEquals(tab, from.Current);
        bool active = ReferenceEquals(tab, Active);
        tab.EndTypeAhead();
        to.Current.EndTypeAhead();
        from.Remove(tab);
        if (active)
        {
            tab.IsActive = false;
            Active = from.Current;
            from.Current.IsActive = true;
        }

        to.InsertAt(tab, before);
        Show(to, tab);
        SaveTabs();
        // Together: a slow server on one side does not keep the other waiting.
        await Task.WhenAll(tab.ShowTabAsync(), shown ? from.Current.ShowTabAsync() : Task.CompletedTask);
    }

    /// <summary>
    /// What a search found, as a folder (docs/adr/0060), in a tab of its own beside the active one, so no panel loses
    /// its place; with the side's tabs full, in the active tab, whose Back returns to where it was.
    /// </summary>
    public Task ShowFoundAsync(VfsPath found)
    {
        if (ActiveTabs.Tabs.Count < TabsCodec.MaxTabsPerSide)
        {
            return NewTabAsync(found);
        }

        Active.EndTypeAhead();
        return Active.LoadAsync(found);
    }

    /// <summary>Ctrl+W (Cmd+W): the active tab closes, unless it is its side's last one; the window never does.</summary>
    public Task CloseTabAsync() => CloseTabAsync(Active);

    /// <summary>Closes <paramref name="tab"/> (a middle click on it); the last tab of a side stays.</summary>
    public async Task CloseTabAsync(PanelViewModel tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        PanelTabs side = LeftTabs.Tabs.Contains(tab) ? LeftTabs : RightTabs;
        bool shown = ReferenceEquals(tab, side.Current);
        bool active = ReferenceEquals(tab, Active);
        tab.EndTypeAhead();
        if (!side.Remove(tab))
        {
            return;
        }

        if (active)
        {
            tab.IsActive = false;
            Active = side.Current;
            side.Current.IsActive = true;
            OnPropertyChanged(nameof(Inactive));
        }

        // An operation still running from it reloads nothing: a disposed panel lists nothing.
        tab.Dispose();
        SaveTabs();
        if (shown)
        {
            await side.Current.ShowTabAsync();
        }
    }

    /// <summary>Ctrl+Tab and Ctrl+Shift+Tab: the next or previous tab of the active side, round the ends.</summary>
    public Task StepTabAsync(int step)
    {
        PanelTabs side = ActiveTabs;
        return side.Tabs.Count == 1 ? Task.CompletedTask : SelectTabAsync(side.Neighbour(step));
    }

    /// <summary>A click on a tab: it shows, and its side becomes the active one.</summary>
    public async Task SelectTabAsync(PanelViewModel tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        PanelTabs side = LeftTabs.Tabs.Contains(tab) ? LeftTabs : RightTabs;
        if (ReferenceEquals(tab, side.Current))
        {
            Activate(tab);
            return;
        }

        side.Current.EndTypeAhead();
        Show(side, tab);
        SaveTabs();
        await tab.ShowTabAsync();
    }

    /// <summary>
    /// The tabs the app opens with (docs/adr/0041): the panels on screen stay where they are, and the others are added
    /// around them without listing anything.
    /// </summary>
    public void RestoreTabs(StartupTabs tabs)
    {
        ArgumentNullException.ThrowIfNull(tabs);
        _startPanels = (Left, Right);
        Restore(LeftTabs, tabs.Left);
        Restore(RightTabs, tabs.Right);
    }

    /// <summary>The panels on screen when the tabs were restored: where a startup location resumes.</summary>
    private (PanelViewModel Left, PanelViewModel Right)? _startPanels;

    /// <summary>
    /// Once the plugins are in: a tab on screen that opened at a local folder for want of one goes where it was, unless
    /// the user went elsewhere meanwhile or its plugin is not there (docs/adr/0041).
    /// </summary>
    public async Task ResumeTabsAsync(StartupTabs tabs)
    {
        ArgumentNullException.ThrowIfNull(tabs);
        if (_startPanels is not var (left, right))
        {
            return;
        }

        // The panels that opened on screen, even if another tab shows now: the location is theirs.
        foreach ((PanelViewModel panel, SideStart start) in (ReadOnlySpan<(PanelViewModel, SideStart)>)[(left, tabs.Left), (right, tabs.Right)])
        {
            if (start.Resume is { } location && panel.Path == start.First && panel.CanServe(location))
            {
                await panel.LoadAsync(location);
            }
        }
    }

    /// <summary>Keeps the tabs in settings.json: on opening, closing, moving or switching one, and when the window closes.</summary>
    public void SaveTabs() => Settings.ChooseTabs(LeftTabs.Saved(), RightTabs.Saved());

    /// <summary>
    /// The window's normal place as it last was, kept by the window in memory as it moves (docs/adr/0045); written
    /// only on closing, never on every move.
    /// </summary>
    public WindowPlacement? Placement { get; set; }

    /// <summary>What the app keeps on closing, or before restarting to update: the tabs and the window's place.</summary>
    public void SaveSession()
    {
        SaveTabs();
        if (Placement is { } placement)
        {
            Settings.ChooseWindow(placement);
        }
    }

    private static void Restore(PanelTabs side, SideStart start)
    {
        PanelViewModel shown = side.Current;
        var before = new List<PanelViewModel>(start.Current);
        var after = new List<PanelViewModel>(start.Tabs.Count - start.Current - 1);
        for (int i = 0; i < start.Tabs.Count; i++)
        {
            if (i == start.Current)
            {
                continue;
            }

            PanelViewModel tab = shown.Twin();
            tab.Defer(start.Tabs[i]);
            (i < start.Current ? before : after).Add(tab);
        }

        side.Surround(before, after);
    }

    /// <summary>Puts <paramref name="tab"/> on screen on its side; if that side is the active one, it becomes the active panel.</summary>
    private void Show(PanelTabs side, PanelViewModel tab)
    {
        bool active = ReferenceEquals(side.Current, Active);
        PanelViewModel previous = side.Current;
        side.Select(tab);
        if (active)
        {
            previous.IsActive = false;
            Active = tab;
            tab.IsActive = true;
            OnPropertyChanged(nameof(Inactive));
        }
        else
        {
            Activate(tab);
        }
    }

    /// <summary>
    /// A question of an operation opened or closed: while one is open no panel follows changes, so the folder the answer
    /// is about stays the panel's folder (docs/adr/0054).
    /// </summary>
    public void QuestionOpen(bool open)
    {
        _asking = open;
        HoldWatches();
    }

    private bool _asking;

    /// <summary>No panel follows changes while an operation of the app runs or asks something (docs/adr/0054).</summary>
    private void HoldWatches()
    {
        bool hold = Operations.IsBusy || _asking;
        foreach (PanelViewModel panel in AllPanels)
        {
            panel.HoldWatch = hold;
        }
    }

    private void Follow(System.ComponentModel.PropertyChangedEventArgs change, string side)
    {
        if (change.PropertyName == nameof(PanelTabs.Current))
        {
            OnPropertyChanged(side);
        }
    }

    [RelayCommand]
    public Task Copy() => Operations.CopyAsync(Active, Inactive);

    [RelayCommand]
    public Task Move() => Operations.MoveAsync(Active, Inactive);

    /// <summary>Alt+F5 (docs/adr/0042).</summary>
    [RelayCommand]
    public Task Pack() => Operations.PackAsync(Active, Inactive);

    /// <summary>Alt+F9.</summary>
    [RelayCommand]
    public Task Unpack() => Operations.UnpackAsync(Active, Inactive);

    /// <summary>Alt+Shift+F9.</summary>
    [RelayCommand]
    public Task TestArchives() => Operations.TestArchivesAsync(Active);

    /// <summary>Ctrl+Shift+D, or Cmd+Shift+D on macOS (docs/adr/0062): two files compared byte for byte.</summary>
    [RelayCommand]
    public Task CompareContent() => Operations.CompareContentAsync(Active, Inactive);

    /// <summary>Shift+F2, as in Total Commander (docs/adr/0063): marks what differs between the two panels' folders.</summary>
    [RelayCommand]
    public Task CompareFolders() => Operations.CompareFoldersAsync(Left, Right);

    /// <summary>Alt+Shift+F2 (docs/adr/0063 §6): the same, reading the pairs of the same size; identical ones are not marked.</summary>
    [RelayCommand]
    public Task CompareFoldersByContent() => Operations.CompareFoldersAsync(Left, Right, byContent: true);

    [RelayCommand]
    public Task NewFolder() => Operations.NewFolderAsync(Active, Inactive);

    /// <summary>Shift+F6 (docs/adr/0053): a new name for the entry under the active panel's cursor.</summary>
    [RelayCommand]
    public Task Rename() => Operations.RenameAsync(Active, Inactive);

    /// <summary>
    /// + and − (docs/adr/0050): asks for a pattern and marks (or unmarks) the active panel's shown entries that match.
    /// The dialog starts with the last pattern and check box of this session, so + then Enter repeats it.
    /// </summary>
    public async Task MarkByPatternAsync(bool mark)
    {
        if (Operations.Prompts is not { } prompts)
        {
            return;
        }

        PanelViewModel panel = Active;
        if (await prompts.AskMarkPatternAsync(mark, _markPattern, _markFolders) is not { } choice
            || !MarkPattern.TryParse(choice.Pattern, out MarkPattern? pattern))
        {
            return;
        }

        _markPattern = choice.Pattern.Trim();
        _markFolders = choice.Folders;
        panel.MarkMatching(pattern, mark, choice.Folders);
    }

    [RelayCommand]
    public Task Delete() => Operations.DeleteAsync(Active, Inactive, permanent: false);

    [RelayCommand]
    public Task DeletePermanently() => Operations.DeleteAsync(Active, Inactive, permanent: true);

    [RelayCommand]
    public Task Undo() => Operations.UndoAsync(Active, Inactive);

    /// <summary>The active panel's previous folder (toolbar, Alt+Left).</summary>
    [RelayCommand]
    public Task Back() => Active.BackAsync();

    /// <summary>The active panel's next folder (toolbar, Alt+Right).</summary>
    [RelayCommand]
    public Task Forward() => Active.ForwardAsync();

    /// <summary>The folder holding the active panel's (toolbar, Backspace).</summary>
    [RelayCommand]
    public Task Up() => Active.UpAsync();

    /// <summary>What the empty favorites bar says: how to add one. The key is never translated (invariant 11).</summary>
    public string FavoritesHint => Strings.FavoritesEmpty(OperatingSystem.IsMacOS() ? "⌘D" : "Ctrl+D");

    /// <summary>A tab's close button: what it does and its key, never translated (invariant 11).</summary>
    public string CloseTabTip => Strings.ToolbarTip(Strings.TabsClose, OperatingSystem.IsMacOS() ? "⌘W" : "Ctrl+W");

    /// <summary>The places kept at hand: the bar and the Ctrl/⌘+D menu (docs/adr/0056).</summary>
    public FavoritesViewModel Favorites { get; }

    /// <summary>
    /// Opens a favorite in the active panel, or in a new tab beside it (a middle click). A place that no longer exists
    /// opens at the nearest folder above it, as a restored tab does (docs/adr/0041).
    /// </summary>
    public async Task OpenFavoriteAsync(FavoriteItem item, bool newTab)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (newTab)
        {
            await NewTabAsync(item.Location);
            return;
        }

        Active.EndTypeAhead();
        await Active.OpenNearestAsync(item.Location);
    }

    /// <summary>The servers in use, to see and disconnect (docs/adr/0055).</summary>
    public OpenConnectionsViewModel OpenConnections { get; }

    /// <summary>Opens the connections window (docs/adr/0052); set by the main window, which owns it.</summary>
    public Func<Task>? ShowConnections { get; set; }

    /// <summary>The saved servers (toolbar, Ctrl+F or Cmd+F, as in Total Commander).</summary>
    [RelayCommand]
    public Task Connections() => ShowConnections?.Invoke() ?? Task.CompletedTask;

    /// <summary>Opens the Find files window (docs/adr/0059); set by the main window, which owns it.</summary>
    public Action? ShowSearch { get; set; }

    /// <summary>Find files (toolbar, key bar, Alt+F7 or Option+F7, as in Total Commander).</summary>
    [RelayCommand]
    public Task FindFiles()
    {
        ShowSearch?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>The active panel's folder read again (toolbar, Ctrl+R or Cmd+R).</summary>
    [RelayCommand]
    public Task Refresh() => Active.ReloadAsync();

    public void LoadLanguages()
    {
        if (Languages.Count > 0)
        {
            return;
        }

        // Following the system unless a language was picked: then the longest name that covers what is shown.
        LanguageOption system = LanguageOption.System(Strings);
        Languages.Add(system);
        LanguageOption? current = Settings.Language is null ? system : null;
        foreach (CultureInfo culture in _catalogs.Available())
        {
            var option = new LanguageOption(culture);
            Languages.Add(option);
            if (Settings.Language is not null && IsSameOrParent(culture, Strings.Language)
                && (current?.Culture is null || culture.Name.Length > current.Culture.Name.Length))
            {
                current = option;
            }
        }

        // Selecting what is already shown and saved: the change handler is told to stay quiet.
        _showingSaved = true;
        SelectedLanguage = current;
        _showingSaved = false;
    }

    /// <summary>A pick is saved, even of the language already shown: it stops following the system (docs/adr/0029).</summary>
    partial void OnSelectedLanguageChanged(LanguageOption? value)
    {
        if (value is null || _showingSaved)
        {
            return;
        }

        Settings.ChooseLanguage(value.Culture?.Name);
        (CultureInfo language, PoCatalog? catalog) = value.Culture is { } picked
            ? (picked, _catalogs.Load(picked))
            : _catalogs.Resolve(SystemLanguage);
        if (IsSameOrParent(language, Strings.Language))
        {
            return;
        }

        Strings.Use(language, catalog);
        FlowDirection = DirectionOf(language);
    }

    partial void OnShowHiddenChanged(bool value)
    {
        foreach (PanelViewModel panel in AllPanels)
        {
            panel.ShowHidden = value;
        }

        Settings.ChooseShowHidden(value);
    }

    private static FlowDirection DirectionOf(CultureInfo culture) =>
        culture.TextInfo.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    private static bool IsSameOrParent(CultureInfo candidate, CultureInfo language)
    {
        for (CultureInfo current = language; current.Name.Length > 0; current = current.Parent)
        {
            if (current.Name == candidate.Name)
            {
                return true;
            }
        }

        return false;
    }
}
