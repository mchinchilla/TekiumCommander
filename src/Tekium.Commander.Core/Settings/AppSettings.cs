using Tekium.Commander.Core.Packing;

namespace Tekium.Commander.Core.Settings;

/// <summary>What the user chose, kept in the data folder's settings.json (docs/adr/0028, 0029).</summary>
internal sealed record AppSettings(AppearanceSettings Appearance)
{
    public static AppSettings Default { get; } = new(AppearanceSettings.Default);

    /// <summary>The UI language the user picked, as a culture name; null follows the system (docs/adr/0029).</summary>
    public string? Language { get; init; }

    /// <summary>Whether the panels show hidden entries.</summary>
    public bool ShowHidden { get; init; }

    /// <summary>The toolbar: shown or not, labels, which buttons (docs/adr/0033).</summary>
    public ToolbarSettings Toolbar { get; init; } = ToolbarSettings.Default;

    /// <summary>Whether the app looks for updates by itself, at most once a day (docs/adr/0032).</summary>
    public bool CheckForUpdates { get; init; } = true;

    /// <summary>Where updates come from instead of the built-in address: an https URL, or null (docs/adr/0032).</summary>
    public string? UpdateFeed { get; init; }

    /// <summary>The left panel's tabs when the app last closed; null when none were saved (docs/adr/0041).</summary>
    public SavedTabs? LeftTabs { get; init; }

    /// <summary>The right panel's tabs when the app last closed; null when none were saved (docs/adr/0041).</summary>
    public SavedTabs? RightTabs { get; init; }

    /// <summary>What macOS metadata packing leaves out (docs/adr/0047); offered, and applied, on macOS only.</summary>
    public PackExclusions Packing { get; init; } = PackExclusions.MacMetadata;

    /// <summary>Where the main window was when the app last closed; null opens it where it would the first time (docs/adr/0045).</summary>
    public WindowPlacement? Window { get; init; }
}
