using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Panels;

namespace Tekium.Commander.App.ViewModels;

/// <summary>Two panels, the active one, and the window-wide settings: language, direction, hidden files.</summary>
internal sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly LanguageCatalogs _catalogs;

    public MainWindowViewModel(PanelViewModel left, PanelViewModel right, OperationsViewModel operations, RowFormat format, LanguageCatalogs catalogs, SettingsViewModel settings)
    {
        Settings = settings;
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
    }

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

    public void LoadLanguages()
    {
        if (Languages.Count > 0)
        {
            return;
        }

        LanguageOption? current = null;
        foreach (CultureInfo culture in _catalogs.Available())
        {
            var option = new LanguageOption(culture);
            Languages.Add(option);
            if (IsSameOrParent(culture, Strings.Language) && (current is null || culture.Name.Length > current.Culture.Name.Length))
            {
                current = option;
            }
        }

        // Selecting what is already shown: the change handler sees the same language and does nothing.
        SelectedLanguage = current;
    }

    partial void OnSelectedLanguageChanged(LanguageOption? value)
    {
        if (value is null || IsSameOrParent(value.Culture, Strings.Language))
        {
            return;
        }

        Strings.Use(value.Culture, _catalogs.Load(value.Culture));
        FlowDirection = DirectionOf(value.Culture);
    }

    partial void OnShowHiddenChanged(bool value)
    {
        Left.ShowHidden = value;
        Right.ShowHidden = value;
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
