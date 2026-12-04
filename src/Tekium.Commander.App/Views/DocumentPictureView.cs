using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Tekium.Commander.App.Views;

/// <summary>
/// A picture in a document (docs/adr/0038 §4): as wide as the document says, or as the column allows, at the
/// document's proportions, at the start of the line. It takes its place before the picture is decoded, so nothing
/// moves when it arrives.
/// </summary>
internal sealed class DocumentPictureView : Control
{
    private static readonly IBrush Waiting = new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF2));
    private static readonly IPen Edge = new Pen(new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xC8)), 1);
    private static readonly IBrush Note = new SolidColorBrush(Color.FromRgb(0x70, 0x70, 0x70));

    /// <param name="size">Its size in the document, in device-independent pixels.</param>
    public DocumentPictureView(Size size) => Wanted = size;

    /// <summary>Its size in the document.</summary>
    public Size Wanted { get; private set; }

    /// <summary>The picture, once decoded.</summary>
    public Bitmap? Bitmap { get; private set; }

    /// <summary>Said in its place when it cannot be shown; null while it may still come.</summary>
    public string? Problem { get; private set; }

    public void Show(Bitmap bitmap)
    {
        Bitmap = bitmap;
        InvalidateVisual();
    }

    public void ShowProblem(string problem)
    {
        Problem = problem;
        InvalidateVisual();
    }

    /// <summary>The picture's size within <paramref name="width"/>: its own, or narrower at the same proportions.</summary>
    private Size Fitted(double width)
    {
        double fitted = Math.Min(Wanted.Width, width);
        return new Size(fitted, Wanted.Width <= 0 ? 0 : Wanted.Height * fitted / Wanted.Width);
    }

    protected override Size MeasureOverride(Size availableSize) => Fitted(availableSize.Width);

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Fitted(Bounds.Width));
        if (Bitmap is not null)
        {
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
            {
                context.DrawImage(Bitmap, bounds);
            }

            return;
        }

        context.DrawRectangle(Waiting, Problem is null ? null : Edge, bounds.Deflate(0.5));
        if (Problem is not null)
        {
            var text = new FormattedText(Problem, CultureInfo.CurrentUICulture, FlowDirection, Typeface.Default, 12, Note)
            {
                MaxTextWidth = Math.Max(1, bounds.Width - 16),
                TextAlignment = TextAlignment.Center,
            };
            context.DrawText(text, new Point(8, Math.Max(0, (bounds.Height - text.Height) / 2)));
        }
    }
}
