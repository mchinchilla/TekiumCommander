using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Views;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>
/// Find files on the real window (docs/adr/0059): Alt+F7 opens it on the active panel's folder; names and text are
/// found below it; Enter on a result shows it in the active panel; mistakes are said, not thrown.
/// </summary>
public sealed class SearchWindowTests
{
    private static async Task<(MemoryFileSystem Fs, WindowHarness Harness)> OpenAsync()
    {
        var fs = new MemoryFileSystem();
        fs.AddDirectory("/top");
        fs.AddFile("/top/a.zip", "zip");
        fs.AddFile("/top/readme.md", "the version is 2");
        fs.AddDirectory("/top/src");
        fs.AddFile("/top/src/b.zip", "zip");
        fs.AddFile("/top/src/Parser.cs", "class Parser { }");
        var harness = new WindowHarness(fs, fs.Path("/top"));
        await harness.ShowAsync();
        await harness.ViewModel.Left.Completed;
        return (fs, harness);
    }

    private static async Task<SearchWindow> OpenSearchAsync(WindowHarness harness)
    {
        harness.Window.KeyPressQwerty(PhysicalKey.F7, RawInputModifiers.Alt);
        Dispatcher.UIThread.RunJobs();
        await WindowHarness.Until(() => harness.Window.Search is { IsVisible: true });
        return harness.Window.Search!;
    }

    private static SearchViewModel Model(SearchWindow window) => (SearchViewModel)window.DataContext!;

    [Fact]
    public Task TheKeyBarOpensItToo() => UiThread.Run(async () =>
    {
        (_, WindowHarness harness) = await OpenAsync();
        using WindowHarness owned = harness;
        Button key = harness.Window.FindControl<Button>("SearchKeyButton")!;
        Assert.Contains(key.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == (OperatingSystem.IsMacOS() ? "⌥F7" : "Alt+F7"));

        Point center = key.TranslatePoint(new Point(key.Bounds.Width / 2, key.Bounds.Height / 2), harness.Window)!.Value;
        harness.Window.MouseDown(center, MouseButton.Left);
        harness.Window.MouseUp(center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        await WindowHarness.Until(() => harness.Window.Search is { IsVisible: true });

        Assert.Equal("mem:///top", Model(harness.Window.Search!).Places);
        Snapshots.Save(harness.Window, "key-bar-search");
    });

    [Fact]
    public Task AltF7FindsNamesBelowTheActiveFolderAndEnterGoesToTheFile() => UiThread.Run(async () =>
    {
        (MemoryFileSystem fs, WindowHarness harness) = await OpenAsync();
        using WindowHarness owned = harness;
        SearchWindow search = await OpenSearchAsync(harness);
        SearchViewModel vm = Model(search);
        Assert.Equal("mem:///top", vm.Places);

        vm.Names = "*.zip";
        search.FindControl<Button>("StartButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await WindowHarness.Until(() => !vm.IsSearching && vm.Results.Count == 2);
        await vm.Settled;
        Snapshots.Save(search, "search-window");

        Assert.Equal(["mem:///top/a.zip", "mem:///top/src/b.zip"], vm.Results.Select(r => r.Text).Order(StringComparer.Ordinal));
        Assert.Equal(vm.Strings.SearchFound(2), vm.Found);

        vm.Selected = vm.Results.Single(r => r.Text.EndsWith("b.zip", StringComparison.Ordinal));
        search.FocusResults();
        search.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        await WindowHarness.Until(() => harness.ViewModel.Left.Path == fs.Path("/top/src") && harness.Window.Search is null,
            () => $"path {harness.ViewModel.Left.Path}, open {harness.Window.Search is not null}, focus {search.FocusManager?.GetFocusedElement()}");
        await harness.ViewModel.Left.Completed;
        Assert.Equal("b.zip", harness.ViewModel.Left.Rows[harness.ViewModel.Left.SelectedIndex].Name);
    });

    [Fact]
    public Task TextNarrowsTheFilesAndABadExpressionIsSaid() => UiThread.Run(async () =>
    {
        WindowHarness harness = (await OpenAsync()).Harness;
        using WindowHarness owned = harness;
        SearchWindow search = await OpenSearchAsync(harness);
        SearchViewModel vm = Model(search);

        vm.FindText = true;
        vm.Text = "VERSION";
        vm.StartOrStop();
        await vm.Settled;
        Assert.Equal(["mem:///top/readme.md"], vm.Results.Select(r => r.Text));

        vm.TextRegex = true;
        vm.Text = "(unclosed";
        vm.StartOrStop();
        await vm.Settled;
        Assert.True(vm.HasProblem);
        Assert.StartsWith(vm.Strings.SearchErrorPattern(string.Empty).TrimEnd(), vm.Problem, StringComparison.Ordinal);
    });

    [Fact]
    public Task EscapeClosesAndAltF7OpensOnlyOneWindow() => UiThread.Run(async () =>
    {
        WindowHarness harness = (await OpenAsync()).Harness;
        using WindowHarness owned = harness;
        SearchWindow search = await OpenSearchAsync(harness);

        harness.Window.KeyPressQwerty(PhysicalKey.F7, RawInputModifiers.Alt);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(search, harness.Window.Search);

        search.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        await WindowHarness.Until(() => harness.Window.Search is null);
    });
}
