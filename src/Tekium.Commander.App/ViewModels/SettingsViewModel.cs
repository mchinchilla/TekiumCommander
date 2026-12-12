using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Settings;
using Tekium.Commander.Core.Packing;
using Tekium.Commander.Core.Settings;

namespace Tekium.Commander.App.ViewModels;

/// <summary>
/// What Settings shows and keeps (docs/adr/0028). Every change applies at once and is saved at once: there is no
/// Apply button to forget. The choices are indexes because the screen lists them in enum order.
/// </summary>
internal sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsFile? _file;
    private AppSettings _saved;

    /// <param name="strings">The texts of the screen.</param>
    /// <param name="file">Where choices are saved; none keeps them for the session only (tests).</param>
    /// <param name="initial">What the app starts with.</param>
    public SettingsViewModel(Strings strings, SettingsFile? file, AppSettings initial)
    {
        ArgumentNullException.ThrowIfNull(initial);
        Strings = strings;
        _file = file;
        _saved = initial;
        Appearance = initial.Appearance;
        var options = new List<ToolbarButtonOption>();
        for (var button = ToolbarButtons.Back; button <= ToolbarButtons.CompareContent; button = (ToolbarButtons)((int)button << 1))
        {
            options.Add(new ToolbarButtonOption(button, initial.Toolbar.Buttons.HasFlag(button), strings, ChooseToolbarButton));
        }

        ToolbarOptions = options;
        strings.LanguageChanged += (_, _) =>
        {
            foreach (ToolbarButtonOption option in options)
            {
                option.Relabel();
            }

            OnPropertyChanged(nameof(VersionText));
        };
    }

    /// <summary>
    /// The build's version with the first 6 hex digits of its commit, as in 0.5.0+32ff5f (docs/adr/0046); none in tests
    /// and the previewer. Set once, at composition.
    /// </summary>
    public string? Version { get; init; }

    /// <summary>The version line at the foot of Settings: "0.5.0 (32ff5f)"; empty without a version.</summary>
    public string VersionText => Version is { Length: > 0 } version
        ? Strings.SettingsVersion(version.Replace("+", " (", StringComparison.Ordinal) + (version.Contains('+', StringComparison.Ordinal) ? ")" : string.Empty))
        : string.Empty;

    public Strings Strings { get; }

    /// <summary>The look the windows apply; replaced, never mutated, on every change.</summary>
    [ObservableProperty]
    public partial AppearanceSettings Appearance { get; private set; }

    /// <summary>The last save failed: the choice holds until the app closes.</summary>
    [ObservableProperty]
    public partial bool NotSaved { get; private set; }

    /// <summary>A see-through window was asked for and the system did not grant it: the window stays solid.</summary>
    [ObservableProperty]
    public partial bool MaterialRefused { get; set; }

    /// <summary>The UI language picked, as a culture name; null follows the system (docs/adr/0029).</summary>
    public string? Language => _saved.Language;

    /// <summary>Whether the panels show hidden entries.</summary>
    public bool ShowHidden => _saved.ShowHidden;

    public int MaterialIndex
    {
        get => (int)Appearance.Material;
        set
        {
            if (value is >= (int)WindowMaterial.Solid and <= (int)WindowMaterial.Blurred)
            {
                Change(Appearance with { Material = (WindowMaterial)value });
            }
        }
    }

    public int CornersIndex
    {
        get => (int)Appearance.Corners;
        set
        {
            if (value is >= (int)CornerStyle.Rounded and <= (int)CornerStyle.Square)
            {
                Change(Appearance with { Corners = (CornerStyle)value });
            }
        }
    }

    public int DensityIndex
    {
        get => (int)Appearance.Density;
        set
        {
            if (value is >= (int)RowDensity.Compact and <= (int)RowDensity.Comfortable)
            {
                Change(Appearance with { Density = (RowDensity)value });
            }
        }
    }

    /// <summary>Saves the language picked in the toolbar; null goes back to following the system.</summary>
    public void ChooseLanguage(string? language) => Save(_saved with { Language = language });

    /// <summary>Saves the toolbar's hidden-files toggle.</summary>
    public void ChooseShowHidden(bool show) => Save(_saved with { ShowHidden = show });

    /// <summary>The left side's tabs as last kept (docs/adr/0041).</summary>
    public SavedTabs? LeftTabs => _saved.LeftTabs;

    /// <summary>The right side's tabs as last kept.</summary>
    public SavedTabs? RightTabs => _saved.RightTabs;

    /// <summary>Where the main window was when the app last closed (docs/adr/0045).</summary>
    public WindowPlacement? Window => _saved.Window;

    /// <summary>Saves where the main window is; the same place again writes nothing.</summary>
    public void ChooseWindow(WindowPlacement? placement) => Save(_saved with { Window = placement });

    /// <summary>Saves both sides' tabs (docs/adr/0041); the same tabs again write nothing.</summary>
    public void ChooseTabs(SavedTabs? left, SavedTabs? right) => Save(_saved with { LeftTabs = left, RightTabs = right });

    /// <summary>The servers kept in the connections window (docs/adr/0052).</summary>
    public IReadOnlyList<SavedConnection> Connections => _saved.Connections;

    /// <summary>Saves the connections in this order; the same ones again write nothing.</summary>
    public void ChooseConnections(IReadOnlyList<SavedConnection> connections) => Save(_saved with { Connections = connections });

    /// <summary>The places kept at hand (docs/adr/0056).</summary>
    public IReadOnlyList<SavedFavorite> Favorites => _saved.Favorites;

    /// <summary>Saves the favorites in this order; the same ones again write nothing.</summary>
    public void ChooseFavorites(IReadOnlyList<SavedFavorite> favorites)
    {
        if (favorites.SequenceEqual(_saved.Favorites))
        {
            return;
        }

        Save(_saved with { Favorites = favorites });
        OnPropertyChanged(nameof(Favorites));
    }

    /// <summary>The Settings check box, and the strip's right-click menu: the favorites bar over the panels (docs/adr/0056).</summary>
    public bool FavoritesBar
    {
        get => _saved.FavoritesBar;
        set
        {
            if (value != _saved.FavoritesBar)
            {
                Save(_saved with { FavoritesBar = value });
                OnPropertyChanged();
            }
        }
    }

    /// <summary>The toolbar as chosen (docs/adr/0033); the main window rebuilds it when this changes.</summary>
    public ToolbarSettings Toolbar => _saved.Toolbar;

    /// <summary>The Settings check box, and the strip's right-click menu.</summary>
    public bool ToolbarVisible
    {
        get => _saved.Toolbar.Visible;
        set => ChooseToolbar(_saved.Toolbar with { Visible = value });
    }

    public bool ToolbarLabels
    {
        get => _saved.Toolbar.Labels;
        set => ChooseToolbar(_saved.Toolbar with { Labels = value });
    }

    /// <summary>One check box per button, in the toolbar's order.</summary>
    public IReadOnlyList<ToolbarButtonOption> ToolbarOptions { get; }

    /// <summary>
    /// Whether Settings offers what packing leaves out (docs/adr/0047): macOS only, where the Finder leaves those files.
    /// Settable for tests.
    /// </summary>
    public bool PackingOffered { get; init; } = OperatingSystem.IsMacOS();

    /// <summary>What a pack leaves out: the choice where it is offered, nothing elsewhere.</summary>
    public PackExclusions PackExclusions => PackingOffered ? _saved.Packing : PackExclusions.None;

    /// <summary>The Settings check box for .DS_Store.</summary>
    public bool PackSkipsDsStore
    {
        get => _saved.Packing.DesktopServicesStore;
        set => ChoosePacking(_saved.Packing with { DesktopServicesStore = value });
    }

    /// <summary>The Settings check box for __MACOSX folders and ._ files.</summary>
    public bool PackSkipsAppleDouble
    {
        get => _saved.Packing.AppleDouble;
        set => ChoosePacking(_saved.Packing with { AppleDouble = value });
    }

    /// <summary>Whether the app looks for updates by itself (docs/adr/0032).</summary>
    public bool CheckForUpdates => _saved.CheckForUpdates;

    /// <summary>Saves the Settings check box for automatic update checks.</summary>
    public void ChooseCheckForUpdates(bool check) => Save(_saved with { CheckForUpdates = check });

    private void ChoosePacking(PackExclusions next)
    {
        if (next == _saved.Packing)
        {
            return;
        }

        Save(_saved with { Packing = next });
        OnPropertyChanged(nameof(PackExclusions));
        OnPropertyChanged(nameof(PackSkipsDsStore));
        OnPropertyChanged(nameof(PackSkipsAppleDouble));
    }

    private void ChooseToolbarButton(ToolbarButtons button, bool on) =>
        ChooseToolbar(_saved.Toolbar with { Buttons = on ? _saved.Toolbar.Buttons | button : _saved.Toolbar.Buttons & ~button });

    private void ChooseToolbar(ToolbarSettings next)
    {
        if (next == _saved.Toolbar)
        {
            return;
        }

        Save(_saved with { Toolbar = next });
        OnPropertyChanged(nameof(Toolbar));
        OnPropertyChanged(nameof(ToolbarVisible));
        OnPropertyChanged(nameof(ToolbarLabels));
    }

    private void Change(AppearanceSettings next)
    {
        if (next == Appearance)
        {
            return;
        }

        Appearance = next;
        OnPropertyChanged(nameof(MaterialIndex));
        OnPropertyChanged(nameof(CornersIndex));
        OnPropertyChanged(nameof(DensityIndex));
        Save(_saved with { Appearance = next });
    }

    /// <summary>Writes the whole file when something changed; the same value again writes nothing.</summary>
    private void Save(AppSettings next)
    {
        if (next == _saved)
        {
            return;
        }

        _saved = next;
        if (_file is null)
        {
            return;
        }

        SettingsWrite written = _file.Write(next);
#pragma warning disable CA1508 // Its flow analysis predates unions: every arm is reachable.
        NotSaved = written switch
        {
            SettingsSaved => false,
            SettingsNotSaved failed => Failed(failed),
            null => throw new InvalidOperationException("The settings file returned no result."),
        };
#pragma warning restore CA1508
    }

    private bool Failed(SettingsNotSaved failed)
    {
        Trace.TraceWarning("settings: {0} not saved: {1}", _file?.Path, failed.Reason);
        return true;
    }
}
