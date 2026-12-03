using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Settings;
using Tekium.Commander.Core.Settings;

namespace Tekium.Commander.App.ViewModels;

/// <summary>
/// What Settings shows and keeps (docs/adr/0028). Every change applies at once and is saved at once: there is no
/// Apply button to forget. The choices are indexes because the screen lists them in enum order.
/// </summary>
internal sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsFile? _file;

    /// <param name="strings">The texts of the screen.</param>
    /// <param name="file">Where choices are saved; none keeps them for the session only (tests).</param>
    /// <param name="initial">What the app starts with.</param>
    public SettingsViewModel(Strings strings, SettingsFile? file, AppSettings initial)
    {
        ArgumentNullException.ThrowIfNull(initial);
        Strings = strings;
        _file = file;
        Appearance = initial.Appearance;
    }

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

    /// <summary>Reads the user's settings; anything but a good file means the defaults, and only a bad one is logged.</summary>
    public static SettingsViewModel Load(Strings strings, SettingsFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        SettingsRead read = file.Read();
#pragma warning disable CA1508 // Its flow analysis predates unions: every arm is reachable.
        AppSettings settings = read switch
        {
            AppSettings found => found,
            SettingsMissing => AppSettings.Default,
            SettingsUnreadable unreadable => Logged(AppSettings.Default, "unreadable", unreadable.Reason),
            SettingsMalformed malformed => Logged(AppSettings.Default, "malformed", malformed.Reason),
            null => throw new InvalidOperationException("The settings file returned no result."),
        };
#pragma warning restore CA1508
        return new SettingsViewModel(strings, file, settings);

        AppSettings Logged(AppSettings fallback, string what, string reason)
        {
            Trace.TraceWarning("settings: {0} is {1}, defaults used: {2}", file.Path, what, reason);
            return fallback;
        }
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
        if (_file is null)
        {
            return;
        }

        SettingsWrite written = _file.Write(new AppSettings(next));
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
