using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.App.Views;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.App.Tests.Viewing;

/// <summary>Finding text in a presentation, with the real presentation viewer (docs/adr/0061).</summary>
public sealed class SlideFindTests : IDisposable
{
    /// <summary>English metric units in a point.</summary>
    private const long Emu = 12_700;

    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-pptx-find-").FullName;
    private static string Plugins => Path.Combine(AppContext.BaseDirectory, "viewer-plugins");

    public SlideFindTests() =>
        File.WriteAllBytes(Path.Combine(_folder, "deck.pptx"), PptxBytes.Presentation(
            [
                new PptxSlide(PptxBytes.Shape(2, 100 * Emu, 100 * Emu, 400 * Emu, 60 * Emu, text: "Plain words")),
                new PptxSlide(PptxBytes.Shape(2, 100 * Emu, 200 * Emu, 400 * Emu, 60 * Emu, text: "find the needle here")),
                new PptxSlide(PptxBytes.Shape(2, 100 * Emu, 100 * Emu, 400 * Emu, 60 * Emu, text: "Nothing here")) { Notes = "Say: the needle is in the notes" },
            ]));

    [Fact]
    public Task FindNextGoesToTheSlideMarksTheTextAndReadsTheNotes() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (SlideViewerWindow window, SlideViewerViewModel viewer) = await ShowAsync(harness);
        SlidesView slides = window.GetVisualDescendants().OfType<SlidesView>().Single();
        SelectableTextBlock notes = window.FindControl<SelectableTextBlock>("Notes")!;

        Press(window, PhysicalKey.F7);
        window.KeyTextInput("needle");
        Press(window, PhysicalKey.Enter);

        await WindowHarness.Until(() => viewer.Found is not null);
        Render(window);
        Assert.Equal(1, viewer.Current);
        Assert.Equal(viewer.Strings.ViewerFindPosition(1, 2), viewer.Find.Status);
        Assert.Equal(viewer.Found, slides.Found);

        // The mark is where the word is drawn: inside its box, a small part of it.
        SlideFound found = viewer.Found!.Value;
        using (var drawing = new SlideDrawing(viewer.Presentation.Slides[1], viewer.Presentation.Width, viewer.Presentation.Height, viewer.Pictures, viewer.Strings, FontFamily.Default, () => { }))
        {
            var marked = new DrawingGroup();
            using (DrawingContext context = marked.Open())
            {
                drawing.DrawMark(context, found.Text!, found.Paragraph, found.Start, found.Length, Brushes.Cyan);
            }

            Rect mark = marked.GetBounds();
            Assert.True(new Rect(100, 200, 400, 60).Contains(mark), $"the mark is at {mark}");
            Assert.InRange(mark.Width, 10, 200);
        }

        Snapshots.Save(window, "viewer-find-pptx");

        // In the notes: the slide changes and the words are selected there.
        Press(window, PhysicalKey.Enter);
        await WindowHarness.Until(() => viewer.Current == 2);
        Render(window);
        Assert.Equal(viewer.Strings.ViewerFindPosition(2, 2), viewer.Find.Status);
        Assert.Equal("needle", notes.SelectedText);

        Press(window, PhysicalKey.Enter);
        await WindowHarness.Until(() => viewer.Current == 1);
        Render(window);
        Assert.Equal(viewer.Strings.ViewerFindPositionWrappedStart(1, 2), viewer.Find.Status);

        // Esc: the mark goes with the bar.
        Press(window, PhysicalKey.Escape);
        Assert.Null(slides.Found);
        Assert.True(window.IsVisible);

        window.Close();
        await viewer.Closed;
    });

    [Fact]
    public Task WhatIsTypedInTheBoxNeverTurnsTheSlide() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (SlideViewerWindow window, SlideViewerViewModel viewer) = await ShowAsync(harness);

        Press(window, PhysicalKey.F, RawInputModifiers.Control);
        Press(window, PhysicalKey.Space);
        window.KeyTextInput(" ");
        Press(window, PhysicalKey.End);

        Assert.Equal(0, viewer.Current);
        Assert.Equal(" ", viewer.Find.Text);

        window.Close();
        await viewer.Closed;
    });

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private async Task<WindowHarness> OpenAsync()
    {
        var harness = new WindowHarness(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), VfsPath.Local(_folder), plugins: Plugins);
        await harness.ShowAsync();
        await WindowHarness.Until(() => harness.Catalog.Viewers.Count == ViewerPlugins.Count);
        await harness.ViewModel.Left.Completed;
        return harness;
    }

    private async Task<(SlideViewerWindow Window, SlideViewerViewModel Viewer)> ShowAsync(WindowHarness harness)
    {
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(Path.Combine(_folder, "deck.pptx")));
        SlideViewerViewModel viewer = Assert.IsType<SlideViewerReady>(opening.Value).Viewer;
        var window = new SlideViewerWindow(viewer);
        window.Show(harness.Window);
        Render(window);
        return (window, viewer);
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame())
        {
        }

        Dispatcher.UIThread.RunJobs();
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
        window.KeyReleaseQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
    }
}
