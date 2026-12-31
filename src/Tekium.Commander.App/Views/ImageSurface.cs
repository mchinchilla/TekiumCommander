using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.App.Views;

/// <summary>
/// Draws one image upright, fitted to the view or at a zoom, and pans it (docs/adr/0036 §4). Zoom is relative to the
/// original size: 100 % is one image pixel per device-independent pixel, whatever size was decoded to show it.
/// </summary>
internal sealed class ImageSurface : Control
{
    public static readonly StyledProperty<Bitmap?> SourceProperty =
        AvaloniaProperty.Register<ImageSurface, Bitmap?>(nameof(Source));

    public static readonly StyledProperty<ImageOrientation> OrientationProperty =
        AvaloniaProperty.Register<ImageSurface, ImageOrientation>(nameof(Orientation), ImageOrientation.Normal);

    /// <summary>The original stored width: what 100 % means, when the bitmap was decoded smaller.</summary>
    public static readonly StyledProperty<int> StoredWidthProperty =
        AvaloniaProperty.Register<ImageSurface, int>(nameof(StoredWidth));

    public static readonly StyledProperty<int> StoredHeightProperty =
        AvaloniaProperty.Register<ImageSurface, int>(nameof(StoredHeight));

    public static readonly DirectProperty<ImageSurface, double> ZoomProperty =
        AvaloniaProperty.RegisterDirect<ImageSurface, double>(nameof(Zoom), s => s.Zoom);

    /// <summary>The zoom steps of + and −, as fractions of the original size.</summary>
    private static readonly double[] Steps = [0.05, 0.1, 0.25, 1.0 / 3, 0.5, 2.0 / 3, 1, 1.5, 2, 3, 4, 6, 8, 12, 16];

    private const double PanStep = 48;

    private bool _fitted = true;
    private double _chosenZoom = 1;
    private double _zoom = 1;

    /// <summary>The point of the upright image at the view's centre, from 0 to 1 on each side.</summary>
    private Point _centre = new(0.5, 0.5);

    static ImageSurface()
    {
        AffectsRender<ImageSurface>(SourceProperty, OrientationProperty, StoredWidthProperty, StoredHeightProperty);
        FocusableProperty.OverrideDefaultValue<ImageSurface>(true);
        ClipToBoundsProperty.OverrideDefaultValue<ImageSurface>(true);
    }

    public Bitmap? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public ImageOrientation Orientation
    {
        get => GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    public int StoredWidth
    {
        get => GetValue(StoredWidthProperty);
        set => SetValue(StoredWidthProperty, value);
    }

    public int StoredHeight
    {
        get => GetValue(StoredHeightProperty);
        set => SetValue(StoredHeightProperty, value);
    }

    /// <summary>The zoom shown, fitted or chosen.</summary>
    public double Zoom
    {
        get => _zoom;
        private set => SetAndRaise(ZoomProperty, ref _zoom, value);
    }

    /// <summary>Whether the image follows the view's size (until a zoom is chosen).</summary>
    public bool IsFitted => _fitted;

    /// <summary>
    /// The matrix that turns the stored pixels upright, about their centre (EXIF orientations 1–8). Avalonia multiplies
    /// row vectors: x' = x·M11 + y·M21, y' = x·M12 + y·M22.
    /// </summary>
    internal static Matrix Upright(ImageOrientation orientation) => orientation switch
    {
        ImageOrientation.FlipHorizontal => new Matrix(-1, 0, 0, 1, 0, 0),
        ImageOrientation.Rotate180 => new Matrix(-1, 0, 0, -1, 0, 0),
        ImageOrientation.FlipVertical => new Matrix(1, 0, 0, -1, 0, 0),
        ImageOrientation.Transpose => new Matrix(0, 1, 1, 0, 0, 0),
        ImageOrientation.Rotate90 => new Matrix(0, 1, -1, 0, 0, 0),
        ImageOrientation.Transverse => new Matrix(0, -1, -1, 0, 0, 0),
        ImageOrientation.Rotate270 => new Matrix(0, -1, 1, 0, 0, 0),
        _ => Matrix.Identity,
    };

    /// <summary>Whether the orientation turns the image a quarter, swapping its sides.</summary>
    internal static bool SwapsSides(ImageOrientation orientation) =>
        orientation is ImageOrientation.Transpose or ImageOrientation.Rotate90 or ImageOrientation.Transverse or ImageOrientation.Rotate270;

    /// <summary>
    /// A bitmap of its own with the whole image upright, at the size it was decoded, whatever the zoom; null with no
    /// image. For the clipboard, which keeps it after the viewer let go of its pixels (docs/adr/0068).
    /// </summary>
    public Bitmap? UprightCopy()
    {
        if (Source is not { } bitmap)
        {
            return null;
        }

        PixelSize stored = bitmap.PixelSize;
        PixelSize size = SwapsSides(Orientation) ? new PixelSize(stored.Height, stored.Width) : stored;
        var copy = new RenderTargetBitmap(size);
        using (DrawingContext context = copy.CreateDrawingContext())
        using (context.PushTransform(Upright(Orientation) * Matrix.CreateTranslation(size.Width / 2.0, size.Height / 2.0)))
        {
            context.DrawImage(bitmap, new Rect(bitmap.Size), new Rect(-stored.Width / 2.0, -stored.Height / 2.0, stored.Width, stored.Height));
        }

        return copy;
    }

    /// <summary>The next larger step.</summary>
    public void ZoomIn() => Choose(Next(Zoom, up: true));

    /// <summary>The next smaller step.</summary>
    public void ZoomOut() => Choose(Next(Zoom, up: false));

    /// <summary>The whole image in the view, never enlarged.</summary>
    public void Fit()
    {
        _fitted = true;
        _centre = new Point(0.5, 0.5);
        UpdateZoom();
    }

    /// <summary>One image pixel per device-independent pixel.</summary>
    public void ActualSize() => Choose(1);

    /// <summary>Moves the view over the image by steps, as the arrow keys do.</summary>
    public void Pan(int across, int down) => PanBy(across * PanStep, down * PanStep);

    public override void Render(DrawingContext context)
    {
        Size upright = UprightSize();
        if (Source is not { } bitmap || upright.Width <= 0 || upright.Height <= 0 || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        // The pointer finds a control only where it draws something: the menu and the wheel work beside the image too.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));

        Size shown = upright * Zoom;
        ClampCentre(shown);
        Point middle = new(
            (Bounds.Width / 2) + ((0.5 - _centre.X) * shown.Width),
            (Bounds.Height / 2) + ((0.5 - _centre.Y) * shown.Height));

        // Stored as in the file, about its centre; then turned upright and moved to its place.
        double storedWidth = (SwapsSides(Orientation) ? shown.Height : shown.Width);
        double storedHeight = (SwapsSides(Orientation) ? shown.Width : shown.Height);
        // Fitted, a photo is drawn several times smaller: the default sampling would alias fine detail.
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
        using (context.PushTransform(Upright(Orientation) * Matrix.CreateTranslation(middle.X, middle.Y)))
        {
            context.DrawImage(bitmap, new Rect(bitmap.Size), new Rect(-storedWidth / 2, -storedHeight / 2, storedWidth, storedHeight));
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta)
        {
            if (e.Delta.Y > 0)
            {
                ZoomIn();
            }
            else if (e.Delta.Y < 0)
            {
                ZoomOut();
            }
        }
        else
        {
            PanBy(-e.Delta.X * PanStep, -e.Delta.Y * PanStep);
        }

        e.Handled = true;
        base.OnPointerWheelChanged(e);
    }

    private Size UprightSize() => SwapsSides(Orientation) ? new Size(StoredHeight, StoredWidth) : new Size(StoredWidth, StoredHeight);

    protected override Size ArrangeOverride(Size finalSize)
    {
        Size arranged = base.ArrangeOverride(finalSize);
        UpdateZoom(finalSize);
        return arranged;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == OrientationProperty || change.Property == StoredWidthProperty || change.Property == StoredHeightProperty)
        {
            UpdateZoom();
        }
    }

    private void Choose(double zoom)
    {
        _fitted = false;
        _chosenZoom = zoom;
        UpdateZoom();
    }

    /// <summary>The zoom for the view's size; never during a render, which must not change properties.</summary>
    private void UpdateZoom(Size? size = null)
    {
        Size view = size ?? Bounds.Size;
        Size upright = UprightSize();
        if (_fitted && view.Width > 0 && view.Height > 0 && upright.Width > 0 && upright.Height > 0)
        {
            Zoom = Math.Min(1, Math.Min(view.Width / upright.Width, view.Height / upright.Height));
        }
        else if (!_fitted)
        {
            Zoom = _chosenZoom;
        }

        InvalidateVisual();
    }

    private static double Next(double zoom, bool up)
    {
        if (up)
        {
            foreach (double step in Steps)
            {
                if (step > zoom * 1.001)
                {
                    return step;
                }
            }

            return Steps[^1];
        }

        for (int i = Steps.Length - 1; i >= 0; i--)
        {
            if (Steps[i] < zoom * 0.999)
            {
                return Steps[i];
            }
        }

        return Steps[0];
    }

    private void PanBy(double across, double down)
    {
        Size shown = UprightSize() * Zoom;
        if (shown.Width <= 0 || shown.Height <= 0)
        {
            return;
        }

        _centre = new Point(_centre.X + (across / shown.Width), _centre.Y + (down / shown.Height));
        InvalidateVisual();
    }

    /// <summary>Centred along a side that fits; otherwise the image's edges never come inside the view.</summary>
    private void ClampCentre(Size shown)
    {
        _centre = new Point(Clamp(_centre.X, Bounds.Width, shown.Width), Clamp(_centre.Y, Bounds.Height, shown.Height));

        static double Clamp(double centre, double view, double image) =>
            image <= view ? 0.5 : Math.Clamp(centre, view / 2 / image, 1 - (view / 2 / image));
    }
}
