using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Tekium.Commander.Abstractions.Listing;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>
/// Typing ahead on the real window (docs/adr/0026). A real keyboard sends a key down and then its text; headless sends
/// each on its own, so a typed key here is both, in that order.
/// </summary>
public sealed class TypeAheadWindowTests
{
    [Fact]
    public async Task TypingOverTheRowsMovesTheCursorAndTheKeyboardWithIt()
    {
        string? landed = null, afterDown = null;
        await Run(["alpha/", "beta/", "bravo.txt", "charlie.txt"], async (harness, left) =>
        {
            Type(harness, "b");
            Type(harness, "r");
            landed = Cursor(left);

            Press(harness, PhysicalKey.ArrowDown);
            await WindowHarness.Until(() => true);
            afterDown = Cursor(left);
        });

        Assert.Equal("bravo.txt", landed);
        Assert.Equal("charlie.txt", afterDown);
    }

    [Fact]
    public async Task SpaceWhileTypingIsPartOfTheNameAndMarksNothing()
    {
        string? landed = null;
        int marked = -1;
        await Run(["my docs/", "my music/", "mydata.txt"], async (harness, left) =>
        {
            Type(harness, "m");
            Type(harness, "y");
            Type(harness, " ", PhysicalKey.Space);
            Type(harness, "m");
            await WindowHarness.Until(() => true);
            landed = Cursor(left);
            marked = left.MarkedCount;
        });

        Assert.Equal("my music", landed);
        Assert.Equal(0, marked);
    }

    [Fact]
    public async Task SpaceWithNothingTypedStillMarks()
    {
        int marked = -1;
        await Run(["alpha/", "beta/"], async (harness, left) =>
        {
            Press(harness, PhysicalKey.ArrowDown);
            Press(harness, PhysicalKey.Space);
            await WindowHarness.Until(() => true);
            marked = left.MarkedCount;
        });

        Assert.Equal(1, marked);
    }

    [Fact]
    public async Task SpaceWhoseTextArrivesAnywayMarksAndStartsNoSearch()
    {
        // Some platforms deliver the text of a key the window already used.
        int marked = -1;
        string typed = "unset";
        bool typing = true;
        await Run(["alpha/", "beta/"], async (harness, left) =>
        {
            Press(harness, PhysicalKey.ArrowDown);
            Type(harness, " ", PhysicalKey.Space);
            Press(harness, PhysicalKey.ArrowDown);
            Type(harness, " ", PhysicalKey.Space);
            await WindowHarness.Until(() => true);
            marked = left.MarkedCount;
            typed = left.TypedText;
            typing = left.IsTypingAhead;
        });

        Assert.Equal(2, marked);
        Assert.Equal(string.Empty, typed);
        Assert.False(typing);
    }

    [Fact]
    public async Task BackspaceWhileTypingEditsTheSearchInsteadOfGoingUp()
    {
        string? location = null, landed = null;
        await Run(["beta/", "bravo.txt"], async (harness, left) =>
        {
            Type(harness, "b");
            Type(harness, "r");
            Press(harness, PhysicalKey.Backspace);
            await WindowHarness.Until(() => true);
            location = left.Location;
            landed = Cursor(left);
        });

        Assert.Equal(Listings.Here.Path, location);
        Assert.Equal("beta", landed);
    }

    [Fact]
    public async Task EscapeEndsTheSearch()
    {
        string typed = "unset";
        await Run(["beta/"], async (harness, left) =>
        {
            Type(harness, "b");
            Press(harness, PhysicalKey.Escape);
            await WindowHarness.Until(() => true);
            typed = left.TypedText;
        });

        Assert.Equal(string.Empty, typed);
    }

    [Fact]
    public async Task TypingInTheFilterBoxDoesNotMoveTheCursor()
    {
        int before = -1, after = -2;
        await Run(["alpha/", "beta/"], async (harness, left) =>
        {
            before = left.SelectedIndex;
            TextBox box = harness.Window.GetVisualDescendants().OfType<TextBox>()
                .First(t => t.Name != "LocationBox" && ReferenceEquals(t.DataContext, left));
            box.Focus();
            harness.Window.KeyTextInput("b");
            await left.Settled;
            await WindowHarness.Until(() => true);
            after = left.SelectedIndex;
        });

        Assert.Equal(before, after);
    }

    [Fact]
    public async Task AMatchFarDownIsScrolledIntoView()
    {
        bool shown = false;
        await Run(Many(5_000), async (harness, left) =>
        {
            foreach (string key in (string[])["f", "4", "9", "9"])
            {
                Type(harness, key);
            }

            await WindowHarness.Until(() => true);
            ListBox rows = harness.Window.GetVisualDescendants().OfType<ListBox>().First(l => ReferenceEquals(l.DataContext, left));
            await WindowHarness.Until(() => rows.ContainerFromIndex(left.SelectedIndex) is { IsVisible: true });
            shown = Cursor(left) == "f4990.txt";
        });

        Assert.True(shown);
    }

    private static string[] Many(int count)
    {
        var names = new string[count];
        for (int i = 0; i < count; i++)
        {
            names[i] = $"f{i:D4}.txt";
        }

        return names;
    }

    private static Task<int> Run(string[] names, Func<WindowHarness, ViewModels.PanelViewModel, Task> body)
    {
        var provider = new ScriptedProvider();
        provider.Answer(new Listed(Listings.With(Listings.Here, names)));
        provider.Answer(new Listed(Listings.With(Listings.Here, names)));
        return KeyboardTests.Session().Dispatch(
            async () =>
            {
                using var harness = new WindowHarness(provider, Listings.Here);
                await harness.ShowAsync();
                await body(harness, harness.ViewModel.Left);
                return 0;
            },
            TestContext.Current.CancellationToken);
    }

    /// <summary>A printable key as a keyboard sends it: the key, then its text.</summary>
    private static void Type(WindowHarness harness, string text, PhysicalKey? key = null)
    {
        if (key is { } physical)
        {
            harness.Window.KeyPressQwerty(physical, RawInputModifiers.None);
        }

        harness.Window.KeyTextInput(text);
        if (key is { } released)
        {
            harness.Window.KeyReleaseQwerty(released, RawInputModifiers.None);
        }

        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    private static void Press(WindowHarness harness, PhysicalKey key)
    {
        harness.Window.KeyPressQwerty(key, RawInputModifiers.None);
        harness.Window.KeyReleaseQwerty(key, RawInputModifiers.None);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    private static string Cursor(ViewModels.PanelViewModel panel) => panel.Rows[panel.SelectedIndex].Name;
}
