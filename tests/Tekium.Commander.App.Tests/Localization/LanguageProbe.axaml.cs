using Avalonia.Controls;

namespace Tekium.Commander.App.Tests.Localization;

/// <summary>A compiled binding to <c>Strings</c>, to check that a language switch refreshes it.</summary>
internal sealed partial class LanguageProbe : UserControl
{
    public LanguageProbe() => InitializeComponent();

    public string? HeaderText => this.FindControl<TextBlock>("Header")?.Text;
}
