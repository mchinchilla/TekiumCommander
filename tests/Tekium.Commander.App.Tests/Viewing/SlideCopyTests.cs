using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Threading;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.App.Views;
using Tekium.Commander.Core.Viewing;
using Xunit;

namespace Tekium.Commander.App.Tests.Viewing;

/// <summary>Selecting a presentation's text with the real mouse and keys, and copying it (docs/adr/0068).</summary>
[Collection("Clipboard")]   // one for the whole process: these classes take turns
public sealed class SlideCopyTests
{
    private static readonly string Break = Environment.NewLine;

    private static readonly SlideText Title = Text(P("Quarterly plan", 30));
    private static readonly SlideText Body = Text(P("first point") with { ListMarker = "•", Indent = 20, FirstLineIndent = -20 }, P("second point") with { ListMarker = "•", Indent = 20, FirstLineIndent = -20 });
    private static readonly SlideText Turned = Text(P("turned label"));
    private static readonly SlideText Upright = Text(P("upright")) with { Rotation = 270 };
    private static readonly SlideText Name = Text(P("Name"));
    private static readonly SlideText Value = Text(P("Value"));
    private static readonly SlideText North = Text(P("North"));
    private static readonly SlideText Twelve = Text(P("12"));
    private static readonly SlideText Last = Text(P("the last slide", 24, 0xFFFFFF));

    private static readonly Slide First = new(null,
    [
        new SlideElement(50, 20, 500, 60) { Content = Title },
        new SlideElement(50, 100, 300, 120) { Content = Body },
        new SlideElement(400, 200, 200, 40) { Content = Turned, Rotation = 90, FlipHorizontal = true },
        new SlideElement(620, 100, 40, 200) { Content = Upright },
        new SlideElement(50, 260, 300, 60)
        {
            Content = new SlideTable([150, 150], [new SlideTableRow(30, [Cell(Name, 0), Cell(Value, 1)]), new SlideTableRow(30, [Cell(North, 0), Cell(Twelve, 1)])]),
        },
    ])
    {
        Notes = [P("said aloud")],
    };

    // Slide 1 has no text. Slide 2 is dark, with a box over all of it that has none either.
    private static readonly Slide[] Slides =
    [
        First,
        new(null, [new SlideElement(0, 0, 100, 100) { Content = new SlideObject(SlideObjectKind.Chart) }]),
        new(new SolidFill(0xFF1F2A44), [new SlideElement(100, 100, 400, 60) { Content = Last }, new SlideElement(0, 0, 720, 405) { Content = Text(P("")) }]),
    ];

    [Fact]
    public Task DraggingGoesFromOneBoxToAnotherAndAcrossTheTable() => RunAsync(Slides, async (window, viewer, slides) =>
    {
        Drag(window, At(window, 0, Title, 0, 10), At(window, 0, Body, 1, 6));
        Assert.Equal("plan" + Break + "• first point" + Break + "• second", await CopiedAsync(window));

        Drag(window, At(window, 0, Twelve, 0, 1), At(window, 0, Body, 0, 6));   // backwards
        Snapshots.Save(window, "viewer-pptx-selection");
        Assert.Equal(
            string.Join(Break, "point", "• second point", "turned label", "upright", "Name\tValue", "North\t1"),
            await CopiedAsync(window));

        Drag(window, At(window, 0, Value, 0, 1), At(window, 0, Value, 0, 4));
        Assert.Equal("alu", await CopiedAsync(window));
    });

    [Fact]
    public Task TurnedTextIsTakenWhereItIsDrawn() => RunAsync(Slides, async (window, viewer, slides) =>
    {
        // Clockwise about (500, 220): it reads down, between x 480 and 520. Reckoned by hand, not by the view.
        Assert.True(viewer.Texts.TryFind(0, Turned, out int item, out _));
        Rect box = slides.SlideBounds(0);
        double scale = box.Width / 720;
        Point InWindow(double x, double y) => slides.TranslatePoint(new Point(box.X + (x * scale), box.Y + (y * scale)), window)!.Value;
        Click(window, InWindow(510, 125));
        Assert.Equal(new DocumentPlace(item, 0, 0), viewer.Selection!.Value.Caret);
        Click(window, InWindow(510, 318));
        Assert.Equal(new DocumentPlace(item, 0, 12), viewer.Selection!.Value.Caret);

        Point word = At(window, 0, Turned, 0, 9);
        Click(window, word);
        Click(window, word);
        Assert.Equal("label", await CopiedAsync(window));

        // What marks it is inside its box as turned.
        using var drawing = new SlideDrawing(First, 720, 405, viewer.Pictures, viewer.Strings, FontFamily.Default, () => { });
        var marked = new DrawingGroup();
        using (DrawingContext context = marked.Open())
        {
            drawing.DrawMark(context, Turned, 0, 0, 12, Brushes.Cyan);
        }

        Rect mark = marked.GetBounds();
        Assert.True(new Rect(480, 120, 40, 200).Contains(mark), $"the mark is at {mark}");
        Assert.True(mark.Height > mark.Width * 2, $"the mark is at {mark}");

        Drag(window, At(window, 0, Upright, 0, 2), At(window, 0, Upright, 0, 5));
        Assert.Equal("rig", await CopiedAsync(window));
    });

    [Fact]
    public Task TwoClicksTakeTheWordThreeTheParagraphAndShiftExtends() => RunAsync(Slides, async (window, viewer, slides) =>
    {
        Point at = At(window, 0, Body, 0, 7);
        Click(window, at);
        Assert.True(viewer.Selection!.Value.IsEmpty);
        Click(window, at);
        Assert.Equal("point", await CopiedAsync(window));
        Click(window, at);
        Assert.Equal("first point", await CopiedAsync(window));
        Click(window, At(window, 0, Body, 1, 6), RawInputModifiers.Shift);
        Assert.Equal("• first point" + Break + "• second", await CopiedAsync(window));
    });

    [Fact]
    public Task BetweenSlidesAndOnOneWithoutTextIsTheEndOfTheTextAbove() => RunAsync(Slides, async (window, viewer, slides) =>
    {
        DocumentPlace end = viewer.Texts.EndOf(0);
        Rect first = slides.SlideBounds(0);
        Point gap = slides.TranslatePoint(new Point(first.Center.X, first.Bottom + 4), window)!.Value;
        Drag(window, At(window, 0, North, 0, 0), gap);
        Assert.Equal(end, viewer.Selection!.Value.Caret);
        Assert.Equal("North\t12", await CopiedAsync(window));

        slides.GoToSlide(1);
        Render(window);
        Rect second = slides.SlideBounds(1);
        Point middle = slides.TranslatePoint(second.Center, window)!.Value;
        Click(window, middle);
        Click(window, middle);
        Assert.Equal(new DocumentSelection(end, end), viewer.Selection);   // no word there
    });

    [Fact]
    public Task ZoomedAndScrolledItIsStillWhatIsUnderThePointer() => RunAsync(Slides, async (window, viewer, slides) =>
    {
        slides.ActualSize();
        slides.ZoomIn();
        slides.ZoomIn();
        slides.ZoomIn();
        slides.Top = 150;
        slides.Left = 90;
        Render(window);
        Assert.True(slides is { Top: 150, Left: 90 }, $"{slides.Top}, {slides.Left}");

        Drag(window, At(window, 0, Body, 0, 6), At(window, 0, Body, 1, 6));
        Assert.Equal("point" + Break + "• second", await CopiedAsync(window));
    });

    [Fact]
    public Task DraggingPastTheBottomScrollsThroughTheSlides()
    {
        Slide[] many = [.. Enumerable.Range(1, 30).Select(n => new Slide(null, [new SlideElement(50, 50, 500, 60) { Content = Text(P("Slide " + n.ToString(CultureInfo.InvariantCulture))) }]))];
        return RunAsync(many, async (window, viewer, slides) =>
        {
            Point from = At(window, 0, (SlideText)many[0].Elements[0].Content!.Value.Value!, 0, 0);
            var below = new Point(from.X + 200, window.Bounds.Height + 200);
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(below, RawInputModifiers.LeftMouseButton);

            await WindowHarness.Until(() => viewer.Selection!.Value.End.Item > 4);

            window.MouseUp(below, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(default, viewer.Selection!.Value.Start);
            Assert.StartsWith(string.Join(Break, "Slide 1", "Slide 2", "Slide 3", "Slide 4"), await CopiedAsync(window), StringComparison.Ordinal);
        });
    }

    [Fact]
    public Task SelectAllTakesEverySlideAndTheNotesKeepTheirOwn() => RunAsync(Slides, async (window, viewer, slides) =>
    {
        await window.Clipboard!.SetTextAsync("before");
        ViewerMenu menu = Assert.IsType<ViewerMenu>(slides.ContextMenu);
        Point at = At(window, 0, Title, 0, 3);
        RightClick(window, at);
        Assert.True(menu.IsOpen);
        Assert.False(menu.Copy.IsEnabled);
        menu.Close();
        await window.CopyAsync();
        Assert.Equal("before", await window.Clipboard!.TryGetTextAsync());

        Press(window, PhysicalKey.A, RawInputModifiers.Control);
        string all = string.Join(Break, "Quarterly plan", "• first point", "• second point", "turned label", "upright", "Name\tValue", "North\t12", "the last slide");
        Assert.Equal(all, await CopiedAsync(window));
        RightClick(window, at);
        Assert.True(menu.Copy.IsEnabled);
        menu.Close();

        // With the keyboard in the notes, the keys are theirs.
        SelectableTextBlock notes = window.FindControl<SelectableTextBlock>("Notes")!;
        notes.Focus();
        Press(window, PhysicalKey.A, RawInputModifiers.Control);
        Assert.Equal("said aloud", notes.SelectedText);
        Assert.Equal("said aloud", await CopiedAsync(window));

        Click(window, at);
        Press(window, PhysicalKey.A, RawInputModifiers.Control);
        Assert.Equal(all, await CopiedAsync(window));

        // On a dark slide the selection shows too.
        slides.GoToSlide(2);
        Snapshots.Save(window, "viewer-pptx-selection-dark");

        Assert.Null(await viewer.CopyAsync(maxChars: 8));
        Assert.Equal(viewer.Strings.ViewerCopyTooLong(8), viewer.CopyNotice);
    });

    [Fact]
    public Task WithTheKeyboardInTheFindBoxTheKeysAreItsOwn() => RunAsync(Slides, async (window, viewer, slides) =>
    {
        Drag(window, At(window, 0, Title, 0, 0), At(window, 0, Title, 0, 9));
        DocumentSelection? before = viewer.Selection;
        Press(window, PhysicalKey.F7);
        window.KeyTextInput("typed");
        Press(window, PhysicalKey.A, RawInputModifiers.Control);
        Assert.Equal(before, viewer.Selection);
        await Task.CompletedTask;
    });

    [Fact]
    public Task APresentationWithoutTextSelectsNothing() => RunAsync([Slides[1]], async (window, viewer, slides) =>
    {
        Click(window, slides.TranslatePoint(slides.SlideBounds(0).Center, window)!.Value);
        Assert.Null(viewer.Selection);
        viewer.SelectAll();
        Assert.Null(await viewer.CopyAsync());
        Assert.Null(viewer.CopyNotice);
    });

    private static Task RunAsync(Slide[] deck, Func<SlideViewerWindow, SlideViewerViewModel, SlidesView, Task> test) => UiThread.Run(async () =>
    {
        // The window closes it.
#pragma warning disable CA2000
        var viewer = new SlideViewerViewModel(new Presentation("PPTX", 1, 720, 405, deck), "deck.pptx", "/deck.pptx", Formats.Invariant(), _ => { });
#pragma warning restore CA2000
        var window = new SlideViewerWindow(viewer);
        window.Show();
        Render(window);

        await test(window, viewer, window.FindControl<SlidesView>("Slides")!);

        window.Close();
        await viewer.Closed;
    });

    private static SlideText Text(params DocumentParagraph[] paragraphs) => new(paragraphs);

    private static DocumentParagraph P(string text, double size = 18, uint? color = null) =>
        new([new DocumentRun(text, RunStyle.None, size, color)], ParagraphAlignment.Start);

    private static SlideTableCell Cell(SlideText text, int column) => new(text, column, 1, 1) { Bottom = new SlideOutline(0xFF808080, 1) };

    /// <summary>Just inside a character, in the window.</summary>
    private static Point At(SlideViewerWindow window, int slide, SlideText text, int paragraph, int index)
    {
        SlidesView slides = window.FindControl<SlidesView>("Slides")!;
        return slides.TranslatePoint(slides.PointOf(slide, text, paragraph, index), window)!.Value;
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame())
        {
        }

        Dispatcher.UIThread.RunJobs();
    }

    private static void Drag(Window window, Point from, Point to)
    {
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        window.MouseUp(to, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Click(Window window, Point at, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.MouseDown(at, MouseButton.Left, modifiers);
        window.MouseUp(at, MouseButton.Left, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private static void RightClick(Window window, Point at)
    {
        window.MouseDown(at, MouseButton.Right);
        window.MouseUp(at, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task<string?> CopiedAsync(SlideViewerWindow window)
    {
        await window.Clipboard!.ClearAsync();
        Press(window, PhysicalKey.C, RawInputModifiers.Control);
        await WindowHarness.Until(() => window.Clipboard!.TryGetTextAsync() is { IsCompletedSuccessfully: true, Result: not null });
        return await window.Clipboard!.TryGetTextAsync();
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
        window.KeyReleaseQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
    }
}
