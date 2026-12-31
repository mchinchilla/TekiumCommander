using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.Views;
using Tekium.Commander.Core.Viewing;
using Xunit;

namespace Tekium.Commander.App.Tests.Viewing;

/// <summary>
/// The character found at a point of a slide's text, and marked there, is the one drawn there (docs/adr/0068). One object
/// draws and another is asked, so this goes by the pixels: one character at a time is painted red.
/// </summary>
public sealed class SlideTextLayoutTests
{
    private const uint Red = 0xFF0000;
    private const int Width = 280;
    private const int Height = 260;
    private const string Long = "The quick brown fox jumps over the lazy dog and then does it all over again, twice";
    private const string Hebrew = "שלום עולם זה משפט ארוך יותר שנשבר לשורות";

    [Theory]
    [InlineData(ParagraphAlignment.Start)]
    [InlineData(ParagraphAlignment.Center)]
    [InlineData(ParagraphAlignment.End)]
    [InlineData(ParagraphAlignment.Justify)]
    public Task InEachAlignmentAndDirection(ParagraphAlignment alignment) => UiThread.Run(() =>
    {
        Check(P(Long, alignment), 0, 6, 17, 41, 61, 81);
        Check(P(Hebrew, alignment) with { RightToLeft = true, Indent = 20 }, 0, 6, 8, 20, 39);
        return Task.CompletedTask;
    });

    [Fact]
    public Task InMixedRunsListsBrokenLinesAndOtherScripts() => UiThread.Run(() =>
    {
        DocumentRun[] mixed =
        [
            new("Small ", RunStyle.None, 9, null), new("BIG bold ", RunStyle.Bold, 30, null), new("slanted ", RunStyle.Italic, 14, null),
            new("mono code ", RunStyle.Monospace, 14, null), new("sup", RunStyle.Superscript, 30, null), new(" and more so that it wraps", RunStyle.None, 0, null),
        ];
        Check(new DocumentParagraph(mixed, ParagraphAlignment.Start), 0, 6, 11, 16, 24, 30, 34, 46);
        Check(new DocumentParagraph(mixed, ParagraphAlignment.Center) { LineSpacing = 1.5 }, 0, 11, 24, 34, 46);
        Check(P("first line\nsecond line") with { LineSpacing = 0.9 }, 0, 9, 11, 21);
        Check(P("a list item that takes more than one line of its box") with { ListMarker = "•", Indent = 27, FirstLineIndent = -27 }, 0, 10, 45);
        Check(P(Long[..60]), false, 0, 6, 41);   // runs on past its box
        Check(P("漢字とかな交じりの文章はどこでも折り返せるので長い行になる"), 0, 5, 20);
        return Task.CompletedTask;
    });

    /// <summary>Paints each of these characters red in turn, below another paragraph and in each anchor, and asks for it.</summary>
    private static void Check(DocumentParagraph paragraph, params int[] characters) => Check(paragraph, true, characters);

    private static void Check(DocumentParagraph paragraph, bool wrap, params int[] characters)
    {
        string whole = DocumentItem.TextOf(paragraph);
        var canvas = new Canvas();
        // In greys: smoothed by subpixels, as on Linux, the edges of black text are red too.
        TextOptions.SetTextRenderingMode(canvas, TextRenderingMode.Antialias);
        var window = new Window { Width = wrap ? Width : Width * 2, Height = Height, Content = canvas };
        window.Show();
        foreach (int i in characters)
        {
            foreach (SlideTextAnchor anchor in Enum.GetValues<SlideTextAnchor>())
            {
                var text = new SlideText([P("above", ParagraphAlignment.Start), Painted(paragraph, i)]) { Anchor = anchor, Insets = new(11, 5, 9, 4), Wrap = wrap };
                using var layout = new SlideTextLayout(text, Width, Height, new FontFamily("Courier New"));
                canvas.Layout = layout;
                canvas.InvalidateVisual();
                Dispatcher.UIThread.RunJobs();
                Rect drawn = RedPixels(window);

                Rect said = layout.BoundsOf(1, i);
                string where = $"'{whole[i]}' at {i}, {anchor}: drawn at {drawn}, said to be at {said}";
                Assert.True(drawn.Width > 0, where);   // a space would leave nothing
                Assert.True(said.Inflate(2).Contains(drawn), where);
                layout.CaretAt(drawn.Center, out int found, out int character);
                Assert.True((found, character) == (1, i), $"{where}, found {character} of {found}");
            }
        }

        window.Close();
    }

    private static DocumentParagraph Painted(DocumentParagraph paragraph, int index)
    {
        var runs = new List<DocumentRun>();
        foreach (DocumentRun run in paragraph.Runs)
        {
            if (index < 0 || index >= run.Text.Length)
            {
                runs.Add(run);
            }
            else
            {
                runs.Add(run with { Text = run.Text[..index] });
                runs.Add(run with { Text = run.Text[index..(index + 1)], Color = Red });
                runs.Add(run with { Text = run.Text[(index + 1)..] });
            }

            index -= run.Text.Length;
        }

        return paragraph with { Runs = runs };
    }

    private static Rect RedPixels(Window window)
    {
        using WriteableBitmap frame = window.CaptureRenderedFrame()!;
        using ILockedFramebuffer pixels = frame.Lock();
        int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
        bool redFirst = pixels.Format == PixelFormat.Rgba8888;
        for (int y = 0; y < pixels.Size.Height; y++)
        {
            for (int x = 0; x < pixels.Size.Width; x++)
            {
                int color = System.Runtime.InteropServices.Marshal.ReadInt32(pixels.Address, (y * pixels.RowBytes) + (x * 4));
                int red = redFirst ? color & 0xFF : (color >> 16) & 0xFF;
                int green = (color >> 8) & 0xFF;
                if (red > green + 60)
                {
                    left = Math.Min(left, x);
                    right = Math.Max(right, x + 1);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y + 1);
                }
            }
        }

        return right < 0 ? default : new Rect(left, top, right - left, bottom - top);
    }

    private static DocumentParagraph P(string text, ParagraphAlignment alignment = ParagraphAlignment.Start) =>
        new([new DocumentRun(text, RunStyle.None, 16, null)], alignment);

    private sealed class Canvas : Control
    {
        public SlideTextLayout? Layout { get; set; }

        public override void Render(DrawingContext context)
        {
            context.FillRectangle(Brushes.White, new Rect(Bounds.Size));
            Layout?.Draw(context);
        }
    }
}
