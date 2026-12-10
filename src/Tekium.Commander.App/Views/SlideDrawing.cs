using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Viewing;

namespace Tekium.Commander.App.Views;

/// <summary>
/// One slide recorded as a drawing in points (docs/adr/0040 §4): built when the slide comes into view, never while
/// the view renders, and drawn at any zoom by scaling. Its pictures are asked for when it is built and let go when it
/// is disposed; each that arrives builds it again.
/// </summary>
internal sealed class SlideDrawing : IDisposable
{
    /// <summary>A picture is decoded at twice its width at 100 %: sharp on a 2× screen.</summary>
    private const double PictureDensity = 2 * 96.0 / 72;

    private static readonly IBrush Placeholder = new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF2));
    private static readonly IBrush Note = new SolidColorBrush(Color.FromRgb(0x70, 0x70, 0x70));
    private static readonly IPen PlaceholderEdge = new Pen(new SolidColorBrush(Color.FromRgb(0xA6, 0xA6, 0xA6)), 1, new DashStyle([4, 3], 0));

    private readonly Slide _slide;
    private readonly double _width;
    private readonly double _height;
    private readonly DocumentPictures _pictures;
    private readonly Strings _strings;
    private readonly FontFamily _mono;
    private readonly Action _changed;
    private readonly Dictionary<DocumentImage, Bitmap?> _arrived = [];
    private readonly List<DocumentImage> _held = [];
    private bool _disposed;

    /// <param name="slide">The slide.</param>
    /// <param name="width">The presentation's slide width, in points.</param>
    /// <param name="height">Its slide height.</param>
    /// <param name="pictures">Where the pictures are decoded.</param>
    /// <param name="strings">What stands in for what is not drawn.</param>
    /// <param name="mono">The face monospaced text is set in.</param>
    /// <param name="changed">The drawing was built again: the view draws again.</param>
    public SlideDrawing(Slide slide, double width, double height, DocumentPictures pictures, Strings strings, FontFamily mono, Action changed)
    {
        _slide = slide;
        _width = width;
        _height = height;
        _pictures = pictures;
        _strings = strings;
        _mono = mono;
        _changed = changed;
        Build();
        AcquirePictures();
    }

    /// <summary>The match whose mark is being recorded; null while the slide itself is.</summary>
    private SlideFound? _mark;

    private IBrush? _markBrush;

    /// <summary>The last mark recorded, and for which match: drawn again on every frame.</summary>
    private (SlideFound Found, DrawingGroup Drawing)? _marked;

    /// <summary>The slide, in points from its top left corner.</summary>
    public DrawingGroup Drawing { get; private set; } = new();

    /// <summary>
    /// The mark over <paramref name="found"/>, a match on this slide, to draw over <see cref="Drawing"/> (docs/adr/0061):
    /// recorded by the same walk over the elements, so it is placed, turned and laid out as the text it marks.
    /// </summary>
    public DrawingGroup Mark(SlideFound found, IBrush brush)
    {
        if (_marked is { } marked && marked.Found == found)
        {
            return marked.Drawing;
        }

        var drawing = new DrawingGroup();
        _mark = found;
        _markBrush = brush;
        using (DrawingContext context = drawing.Open())
        {
            foreach (SlideElement element in _slide.Elements)
            {
                Element(context, element);
            }
        }

        _mark = null;
        _markBrush = null;
        _marked = (found, drawing);
        return drawing;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (DocumentImage image in _held)
        {
            _pictures.Release(image);
        }

        _held.Clear();
    }

    private void AcquirePictures()
    {
        if (_slide.Background?.Value is PictureFill background)
        {
            Acquire(background.Image, _width);
        }

        foreach (SlideElement element in _slide.Elements)
        {
            if (element.Fill?.Value is PictureFill picture)
            {
                Acquire(picture.Image, picture.Tiled ? picture.Image.Width : element.Width);
            }
        }
    }

    private void Acquire(DocumentImage image, double points)
    {
        if (image.Encoding is null || _held.Contains(image))
        {
            return;
        }

        _held.Add(image);
        _ = ArriveAsync(image, _pictures.AcquireAsync(image, (int)Math.Ceiling(Math.Max(1, points) * PictureDensity)));
    }

    private async Task ArriveAsync(DocumentImage image, Task<Bitmap?> decoding)
    {
        Bitmap? bitmap = await decoding;

        // Never on the stack that asked: a picture decoded already completes at once, and the drawing is being built.
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        if (_disposed)
        {
            return;
        }

        _arrived[image] = bitmap;
        Build();
        _changed();
    }

    private void Build()
    {
        var drawing = new DrawingGroup();
        using (DrawingContext context = drawing.Open())
        {
            var slide = new Rect(0, 0, _width, _height);
            using (context.PushClip(slide))
            {
                context.FillRectangle(Brushes.White, slide);
                if (_slide.Background is { } background)
                {
                    Fill(context, background, new RectangleGeometry(slide), slide.Size, 1);
                }

                foreach (SlideElement element in _slide.Elements)
                {
                    Element(context, element);
                }
            }
        }

        Drawing = drawing;
    }

    private void Element(DrawingContext context, SlideElement element)
    {
        double w = element.Width;
        double h = element.Height;
        Matrix place = Matrix.CreateTranslation(-w / 2, -h / 2)
            * Matrix.CreateRotation(element.Rotation * Math.PI / 180)
            * Matrix.CreateTranslation(element.X + (w / 2), element.Y + (h / 2));
        using (context.PushTransform(place))
        {
            if (_mark is not null)
            {
                // Recording a mark: only the text that holds it, where it is drawn.
                switch (element.Content?.Value)
                {
                    case SlideText text:
                        Text(context, text, w, h);
                        break;
                    case SlideTable table:
                        Table(context, table);
                        break;
                    case SlideObject:
                    case null:
                        break;
                }

                return;
            }

            if (element.Geometry is { } geometry)
            {
                // Flips turn the outline, never the text.
                Matrix flip = Matrix.CreateTranslation(-w / 2, -h / 2)
                    * Matrix.CreateScale(element.FlipHorizontal ? -1 : 1, element.FlipVertical ? -1 : 1)
                    * Matrix.CreateTranslation(w / 2, h / 2);
                using (context.PushTransform(flip))
                {
                    Shape(context, element, geometry);
                }
            }

            switch (element.Content?.Value)
            {
                case SlideText text:
                    Text(context, text, w, h);
                    break;
                case SlideTable table:
                    Table(context, table);
                    break;
                case SlideObject item:
                    Stand(context, new Rect(0, 0, w, h), item.Kind switch
                    {
                        SlideObjectKind.Chart => _strings.ViewerSlidesChart,
                        SlideObjectKind.Diagram => _strings.ViewerSlidesDiagram,
                        SlideObjectKind.Media => _strings.ViewerSlidesMedia,
                        _ => _strings.ViewerSlidesEmbedded,
                    });
                    break;
                case null:
                    break;
            }
        }
    }

    private void Shape(DrawingContext context, SlideElement element, SlideGeometry geometry)
    {
        IPen? pen = element.Outline is { } outline ? Pen(outline) : null;
        foreach (SlidePath path in geometry.Paths)
        {
            StreamGeometry outlineGeometry = Geometry(path);
            if (path.Filled && element.Fill is { } fill)
            {
                Fill(context, fill, outlineGeometry, new Size(element.Width, element.Height), path.Shade);
            }

            if (path.Stroked && pen is not null)
            {
                context.DrawGeometry(null, pen, outlineGeometry);
                Arrows(context, path, element.Outline!.Value);
            }
        }
    }

    private void Fill(DrawingContext context, SlideFill fill, Geometry area, Size size, double shade)
    {
        switch (fill.Value)
        {
            case SolidFill solid:
                context.DrawGeometry(new SolidColorBrush(Shaded(solid.Color, shade)), null, area);
                break;
            case GradientFill gradient:
                context.DrawGeometry(Gradient(gradient, shade), null, area);
                break;
            case PictureFill picture:
                Picture(context, picture, area, size);
                break;
            case null:
                break;
        }
    }

    private void Picture(DrawingContext context, PictureFill picture, Geometry area, Size size)
    {
        if (picture.Image.Encoding is null || (_arrived.TryGetValue(picture.Image, out Bitmap? failed) && failed is null))
        {
            using (context.PushGeometryClip(area))
            {
                Stand(context, new Rect(size), _strings.ViewerDocumentPictureNotShown);
            }

            return;
        }

        if (!_arrived.TryGetValue(picture.Image, out Bitmap? bitmap) || bitmap is null)
        {
            return;   // still decoding: drawn when it arrives
        }

        if (picture.Tiled)
        {
            var tiles = new ImageBrush(bitmap)
            {
                TileMode = TileMode.Tile,
                Stretch = Stretch.Fill,
                DestinationRect = new RelativeRect(0, 0, Math.Max(1, picture.Image.Width), Math.Max(1, picture.Image.Height), RelativeUnit.Absolute),
                Opacity = picture.Opacity,
            };
            context.DrawGeometry(tiles, null, area);
            return;
        }

        // The crop as a part of the picture: a negative crop (a picture smaller than its frame) is space around it.
        SlideInsets crop = picture.Crop;
        double visibleWidth = 1 - crop.Left - crop.Right;
        double visibleHeight = 1 - crop.Top - crop.Bottom;
        if (visibleWidth <= 0 || visibleHeight <= 0)
        {
            return;
        }

        // As a brush over the shape, not DrawImage: a recorded drawing keeps no image drawn into it.
        var whole = new Rect(
            -crop.Left / visibleWidth * size.Width,
            -crop.Top / visibleHeight * size.Height,
            size.Width / visibleWidth,
            size.Height / visibleHeight);
        var brush = new ImageBrush(bitmap)
        {
            Stretch = Stretch.Fill,
            DestinationRect = new RelativeRect(whole, RelativeUnit.Absolute),
            Opacity = picture.Opacity,
        };
        context.DrawGeometry(brush, null, area);
    }

    private void Text(DrawingContext context, SlideText text, double w, double h)
    {
        if (text.Rotation is 90 or 270)
        {
            // Laid out across the box's height, then turned about its centre.
            Matrix turn = Matrix.CreateTranslation(-h / 2, -w / 2)
                * Matrix.CreateRotation(text.Rotation * Math.PI / 180)
                * Matrix.CreateTranslation(w / 2, h / 2);
            using (context.PushTransform(turn))
            {
                Lay(context, text, new SlideTextLayout(text, h, w, _mono));
            }

            return;
        }

        Lay(context, text, new SlideTextLayout(text, w, h, _mono));
    }

    /// <summary>Draws <paramref name="layout"/>, or only the mark over it while a mark is recorded.</summary>
    private void Lay(DrawingContext context, SlideText text, SlideTextLayout layout)
    {
        if (_mark is not { } mark)
        {
            layout.Draw(context);
        }
        else if (ReferenceEquals(mark.Text, text) && _markBrush is { } brush)
        {
            layout.DrawMark(context, mark.Paragraph, mark.Start, mark.Length, brush);
        }
    }

    /// <summary>A table: rows as high as the file says, or as their text needs (docs/adr/0040 §4).</summary>
    private void Table(DrawingContext context, SlideTable table)
    {
        int columns = table.ColumnWidths.Count;
        var lefts = new double[columns + 1];
        for (int c = 0; c < columns; c++)
        {
            lefts[c + 1] = lefts[c] + Math.Max(0, table.ColumnWidths[c]);
        }

        int rows = table.Rows.Count;
        var tops = new double[rows + 1];
        for (int r = 0; r < rows; r++)
        {
            SlideTableRow row = table.Rows[r];
            double height = row.Height;
            foreach (SlideTableCell cell in row.Cells)
            {
                (_, double width) = Span(lefts, cell.Column, cell.ColumnSpan);
                if (width > 0 && cell.RowSpan <= 1)
                {
                    var layout = new SlideTextLayout(cell.Text, width, row.Height, _mono);
                    height = Math.Max(height, layout.Height + cell.Text.Insets.Top + cell.Text.Insets.Bottom);
                }
            }

            tops[r + 1] = tops[r] + height;
        }

        for (int r = 0; r < rows; r++)
        {
            IReadOnlyList<SlideTableCell> cells = table.Rows[r].Cells;
            for (int i = 0; i < cells.Count; i++)
            {
                SlideTableCell cell = cells[i];
                (double x, double width) = Span(lefts, cell.Column, cell.ColumnSpan);
                double height = tops[Math.Min(rows, r + Math.Max(1, cell.RowSpan))] - tops[r];
                if (width <= 0)
                {
                    continue;
                }

                var box = new Rect(x, tops[r], width, height);
                if (cell.Fill is uint fill && _mark is null)
                {
                    context.FillRectangle(new SolidColorBrush(Color.FromUInt32(fill)), box);
                }

                using (context.PushTransform(Matrix.CreateTranslation(box.X, box.Y)))
                {
                    // Laid out again at the row's final height, for its anchor.
                    Lay(context, cell.Text, new SlideTextLayout(cell.Text, width, height, _mono));
                }
            }
        }

        // Borders over every fill, so a neighbour's fill does not cover them. A mark has none: the slide drew them.
        for (int r = 0; _mark is null && r < rows; r++)
        {
            foreach (SlideTableCell cell in table.Rows[r].Cells)
            {
                (double x, double width) = Span(lefts, cell.Column, cell.ColumnSpan);
                double bottom = tops[Math.Min(rows, r + Math.Max(1, cell.RowSpan))];
                Border(context, cell.Left, new Point(x, tops[r]), new Point(x, bottom));
                Border(context, cell.Right, new Point(x + width, tops[r]), new Point(x + width, bottom));
                Border(context, cell.Top, new Point(x, tops[r]), new Point(x + width, tops[r]));
                Border(context, cell.Bottom, new Point(x, bottom), new Point(x + width, bottom));
            }
        }
    }

    private static (double X, double Width) Span(double[] lefts, int column, int span)
    {
        int first = Math.Clamp(column, 0, lefts.Length - 1);
        int last = Math.Clamp(column + Math.Max(1, span), 0, lefts.Length - 1);
        return (lefts[first], lefts[last] - lefts[first]);
    }

    private static void Border(DrawingContext context, SlideOutline? line, Point from, Point to)
    {
        if (line is { } border)
        {
            context.DrawLine(Pen(border), from, to);
        }
    }

    /// <summary>What stands in for something not drawn: a grey box that says what it is.</summary>
    private static void Stand(DrawingContext context, Rect box, string label)
    {
        context.DrawRectangle(Placeholder, PlaceholderEdge, box);
        var text = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typeface.Default, 12, Note)
        {
            MaxTextWidth = Math.Max(1, box.Width - 8),
            TextAlignment = TextAlignment.Center,
            MaxLineCount = 2,
            Trimming = TextTrimming.CharacterEllipsis,
        };
        context.DrawText(text, new Point(box.X + 4, box.Y + ((box.Height - text.Height) / 2)));
    }

    private static Pen Pen(SlideOutline outline)
    {
        // A line of no width is the thinnest the program draws.
        double width = Math.Max(0.5, outline.Width);
        return new Pen(new SolidColorBrush(Color.FromUInt32(outline.Color)), width)
        {
            DashStyle = outline.Dashes is { Count: > 0 } dashes ? new DashStyle(dashes, 0) : null,
            LineJoin = PenLineJoin.Round,
        };
    }

    /// <summary>Arrowheads at an open path's ends, along its first and last segments.</summary>
    private static void Arrows(DrawingContext context, SlidePath path, SlideOutline outline)
    {
        ReadOnlySpan<PathCommand> commands = path.Commands.Span;
        if (commands.Length < 2 || commands[^1].Verb == PathVerb.Close || !(outline.StartArrow || outline.EndArrow))
        {
            return;
        }

        var brush = new SolidColorBrush(Color.FromUInt32(outline.Color));
        double length = Math.Max(4, outline.Width * 3);
        if (outline.EndArrow)
        {
            PathCommand last = commands[^1];
            Point tip = End(last);
            Point from = last.Verb switch
            {
                PathVerb.CubicTo => new Point(last.X2, last.Y2),
                PathVerb.QuadraticTo => new Point(last.X1, last.Y1),
                _ => End(commands[^2]),
            };
            Head(context, brush, from, tip, length);
        }

        if (outline.StartArrow)
        {
            Point tip = End(commands[0]);
            Point toward = commands[1].Verb is PathVerb.CubicTo or PathVerb.QuadraticTo
                ? new Point(commands[1].X1, commands[1].Y1)
                : End(commands[1]);
            Head(context, brush, toward, tip, length);
        }
    }

    private static Point End(PathCommand command) => command.Verb switch
    {
        PathVerb.CubicTo => new Point(command.X3, command.Y3),
        PathVerb.QuadraticTo => new Point(command.X2, command.Y2),
        _ => new Point(command.X1, command.Y1),
    };

    private static void Head(DrawingContext context, IBrush brush, Point from, Point tip, double length)
    {
        Vector direction = tip - from;
        if (direction.Length < 0.001)
        {
            return;
        }

        direction /= direction.Length;
        var across = new Vector(-direction.Y, direction.X);
        Point back = tip - (direction * length);
        var head = new StreamGeometry();
        using (StreamGeometryContext g = head.Open())
        {
            g.BeginFigure(tip, true);
            g.LineTo(back + (across * length / 2));
            g.LineTo(back - (across * length / 2));
            g.EndFigure(true);
        }

        context.DrawGeometry(brush, null, head);
    }

    /// <summary>A path's outline, filled even-odd: a ring inside a ring is a hole.</summary>
    private static StreamGeometry Geometry(SlidePath path)
    {
        var geometry = new StreamGeometry();
        using StreamGeometryContext g = geometry.Open();
        g.SetFillRule(FillRule.EvenOdd);
        bool open = false;
        Point start = default;
        foreach (PathCommand command in path.Commands.Span)
        {
            if (command.Verb == PathVerb.MoveTo)
            {
                if (open)
                {
                    g.EndFigure(false);
                }

                start = new Point(command.X1, command.Y1);
                g.BeginFigure(start, true);
                open = true;
                continue;
            }

            if (command.Verb == PathVerb.Close)
            {
                if (open)
                {
                    g.EndFigure(true);
                    open = false;
                }

                continue;
            }

            if (!open)
            {
                // After a close, a path goes on from where its figure began.
                g.BeginFigure(start, true);
                open = true;
            }

            switch (command.Verb)
            {
                case PathVerb.LineTo:
                    g.LineTo(new Point(command.X1, command.Y1));
                    break;
                case PathVerb.QuadraticTo:
                    g.QuadraticBezierTo(new Point(command.X1, command.Y1), new Point(command.X2, command.Y2));
                    break;
                case PathVerb.CubicTo:
                    g.CubicBezierTo(new Point(command.X1, command.Y1), new Point(command.X2, command.Y2), new Point(command.X3, command.Y3));
                    break;
                default:
                    break;
            }
        }

        if (open)
        {
            g.EndFigure(false);
        }

        return geometry;
    }

    private static IBrush Gradient(GradientFill gradient, double shade)
    {
        var stops = new GradientStops();
        foreach (Tekium.Commander.Abstractions.Viewing.GradientStop stop in gradient.Stops)
        {
            stops.Add(new Avalonia.Media.GradientStop(Shaded(stop.Color, shade), stop.Offset));
        }

        if (gradient.Radial)
        {
            // Out to the farthest corner, as an ellipse across the area.
            (double x, double y) = gradient.Center;
            double reach = Math.Sqrt(Math.Pow(Math.Max(x, 1 - x), 2) + Math.Pow(Math.Max(y, 1 - y), 2));
            var center = new RelativePoint(x, y, RelativeUnit.Relative);
            return new RadialGradientBrush
            {
                GradientStops = stops,
                Center = center,
                GradientOrigin = center,
                RadiusX = new RelativeScalar(reach, RelativeUnit.Relative),
                RadiusY = new RelativeScalar(reach, RelativeUnit.Relative),
            };
        }

        double radians = gradient.Angle * Math.PI / 180;
        double dx = Math.Cos(radians) / 2;
        double dy = Math.Sin(radians) / 2;
        return new LinearGradientBrush
        {
            GradientStops = stops,
            StartPoint = new RelativePoint(0.5 - dx, 0.5 - dy, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0.5 + dx, 0.5 + dy, RelativeUnit.Relative),
        };
    }

    /// <summary>A colour darkened (below 1) or lightened (above 1), its transparency kept.</summary>
    private static Color Shaded(uint argb, double shade)
    {
        var color = Color.FromUInt32(argb);
        if (Math.Abs(shade - 1) < 0.001)
        {
            return color;
        }

        byte Channel(byte value) => shade < 1
            ? (byte)Math.Round(value * shade)
            : (byte)Math.Round(value + ((255 - value) * Math.Min(1, shade - 1)));
        return Color.FromArgb(color.A, Channel(color.R), Channel(color.G), Channel(color.B));
    }
}
