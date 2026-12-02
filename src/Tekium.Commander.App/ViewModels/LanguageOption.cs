using System.Globalization;

namespace Tekium.Commander.App.ViewModels;

/// <summary>A selectable UI language, shown by its own name ("español", "English") as the OS spells it.</summary>
internal sealed class LanguageOption(CultureInfo culture)
{
    public CultureInfo Culture { get; } = culture;

    public string DisplayName { get; } = culture.TextInfo.ToTitleCase(culture.NativeName);
}
