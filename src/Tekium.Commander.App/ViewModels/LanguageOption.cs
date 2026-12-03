using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Tekium.Commander.App.Localization;

namespace Tekium.Commander.App.ViewModels;

/// <summary>
/// A selectable UI language, shown by its own name ("español", "English") as the OS spells it; or the first entry,
/// following the system (docs/adr/0029), shown in the current language and relabelled when it changes.
/// </summary>
internal sealed partial class LanguageOption : ObservableObject
{
    private readonly Strings? _strings;
    private readonly string _name = "";

    public LanguageOption(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        Culture = culture;
        _name = culture.TextInfo.ToTitleCase(culture.NativeName);
    }

    private LanguageOption(Strings strings)
    {
        _strings = strings;
        strings.LanguageChanged += (_, _) => OnPropertyChanged(nameof(DisplayName));
    }

    /// <summary>The language picked; null on the entry that follows the system.</summary>
    public CultureInfo? Culture { get; }

    public bool FollowsSystem => _strings is not null;

    public string DisplayName => _strings?.ToolbarLanguageSystem ?? _name;

    /// <summary>The entry that follows the system's UI language, whatever it becomes.</summary>
    public static LanguageOption System(Strings strings)
    {
        ArgumentNullException.ThrowIfNull(strings);
        return new LanguageOption(strings);
    }
}
