using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using Tekium.Commander.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.Core.Localization;

namespace Tekium.Commander.App.ViewModels;

/// <summary>Two panels, the active one, and the window-wide settings: language, direction, hidden files.</summary>
internal sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly LanguageCatalogs _catalogs;
    private bool _showingSaved;

    public MainWindowViewModel(PanelViewModel left, PanelViewModel right, OperationsViewModel operations, RowFormat format, LanguageCatalogs catalogs, SettingsViewModel settings, UpdatesViewModel? updates = null, ViewersViewModel? viewers = null)
    {
        Settings = settings;
        Viewers = viewers;
        Updates = updates;
        if (updates is not null)
        {
            // After an update the app opens where the left panel was, when that is on the local disk.
            updates.RestartArguments = () => string.Equals(left.Path.Scheme, VfsPath.LocalScheme, StringComparison.OrdinalIgnoreCase) && left.Path.Container is null
                ? [left.Path.Path]
                : [];
        }

        Strings strings = format.Strings;
        Format = format;
        Left = left;
        Right = right;
        Operations = operations;
        Strings = strings;
        _catalogs = catalogs;
        Active = left;
        left.IsActive = true;
        FlowDirection = DirectionOf(strings.Language);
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

    public PanelViewModel Left { get; }

    public PanelViewModel Right { get; }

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

    [RelayCommand]
    public Task Copy() => Operations.CopyAsync(Active, Inactive);

    [RelayCommand]
    public Task Move() => Operations.MoveAsync(Active, Inactive);

    [RelayCommand]
    public Task NewFolder() => Operations.NewFolderAsync(Active, Inactive);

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
        Left.ShowHidden = value;
        Right.ShowHidden = value;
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
