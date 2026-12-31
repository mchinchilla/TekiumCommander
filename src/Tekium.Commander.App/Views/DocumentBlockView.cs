using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.Core.Viewing;

namespace Tekium.Commander.App.Views;

/// <summary>
/// One <see cref="DocumentItem"/> laid out to the column's width (docs/adr/0038 §4): a paragraph becomes a text block
/// of runs, a table a grid of cells, a picture a <see cref="DocumentPictureView"/>. Built again when the item or the
/// zoom changes; the list it is in only builds the ones in view.
/// </summary>
internal sealed class DocumentBlockView : Decorator
{
    public static readonly StyledProperty<DocumentItem?> ItemProperty =
        AvaloniaProperty.Register<DocumentBlockView, DocumentItem?>(nameof(Item));

    /// <summary>The view's zoom, set once on the list and inherited by every block: 1 is the document's own size.</summary>
    public static readonly AttachedProperty<double> ZoomProperty =
        AvaloniaProperty.RegisterAttached<DocumentBlockView, Control, double>("Zoom", 1.0, inherits: true);

    /// <summary>Where the blocks get their pictures, set once on the list.</summary>
    public static readonly AttachedProperty<DocumentPictures?> PicturesProperty =
        AvaloniaProperty.RegisterAttached<DocumentBlockView, Control, DocumentPictures?>("Pictures", inherits: true);

    /// <summary>The match a search found (docs/adr/0061): the block that holds it draws it highlighted.</summary>
    public static readonly AttachedProperty<DocumentFound?> FoundProperty =
        AvaloniaProperty.RegisterAttached<DocumentBlockView, Control, DocumentFound?>("Found", inherits: true);

    /// <summary>What is selected in the document (docs/adr/0068): each block draws its part.</summary>
    public static readonly AttachedProperty<DocumentSelection?> SelectionProperty =
        AvaloniaProperty.RegisterAttached<DocumentBlockView, Control, DocumentSelection?>("Selection", inherits: true);

    /// <summary>Device-independent pixels per point: 100 % is the document's size on paper.</summary>
    internal const double PixelsPerPoint = 96.0 / 72.0;

    /// <summary>Body text when the document does not say, in points: Word's default.</summary>
    internal const double DefaultSize = 11;

    /// <summary>A picture whose size the document does not give, in points.</summary>
    private static readonly Size UnsizedPicture = new(150, 100);

    private static readonly IBrush Ink = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A));
    private static readonly IBrush LinkInk = new SolidColorBrush(Color.FromRgb(0x05, 0x63, 0xC1));
    private static readonly IBrush TableLine = new SolidColorBrush(Color.FromRgb(0xBF, 0xBF, 0xBF));
    private static readonly double[] HeadingSizes = [20, 16, 14, 12, 11, 11];

    private readonly List<DocumentImage> _held = [];
    private DocumentPictures? _heldFrom;
    private bool _picturesLetGo;

    /// <summary>Paragraphs built so far in this build: each one's number, as <see cref="DocumentItem.CollectParagraphs"/> counts.</summary>
    private int _paragraphs;

    /// <summary>The paragraphs built, in that order.</summary>
    private readonly List<DocumentTextBlock> _texts = [];

    public DocumentItem? Item
    {
        get => GetValue(ItemProperty);
        set => SetValue(ItemProperty, value);
    }

    public static double GetZoom(Control control) => control.GetValue(ZoomProperty);

    public static void SetZoom(Control control, double zoom) => control.SetValue(ZoomProperty, zoom);

    public static DocumentPictures? GetPictures(Control control) => control.GetValue(PicturesProperty);

    public static void SetPictures(Control control, DocumentPictures? pictures) => control.SetValue(PicturesProperty, pictures);

    public static DocumentFound? GetFound(Control control) => control.GetValue(FoundProperty);

    public static void SetFound(Control control, DocumentFound? found) => control.SetValue(FoundProperty, found);

    public static DocumentSelection? GetSelection(Control control) => control.GetValue(SelectionProperty);

    public static void SetSelection(Control control, DocumentSelection? selection) => control.SetValue(SelectionProperty, selection);

    /// <summary>The paragraphs built, each at its number.</summary>
    internal IReadOnlyList<DocumentTextBlock> Texts => _texts;

    /// <summary>The paragraph that holds the match, once built: the window brings it into view.</summary>
    public Control? Matched { get; private set; }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemProperty || change.Property == ZoomProperty || change.Property == PicturesProperty)
        {
            Build();
        }
        else if (change.Property == FoundProperty && Item is { } item
            && (ReferenceEquals(change.GetOldValue<DocumentFound?>()?.Item, item) || ReferenceEquals(change.GetNewValue<DocumentFound?>()?.Item, item)))
        {
            Build();   // only the block the match leaves and the one it goes to
        }
        else if (change.Property == SelectionProperty)
        {
            ShowSelection();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _picturesLetGo = _held.Count > 0;
        ReleasePictures();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_picturesLetGo)
        {
            Build();   // its pictures were let go when it left the tree
        }
    }

    private void Build()
    {
        _picturesLetGo = false;
        _paragraphs = 0;
        _texts.Clear();
        Matched = null;
        ReleasePictures();
        DocumentItem? item = Item;
        Child = item is null ? null : Block(item.Block, item.FirstRow, item.RowCount, GetZoom(this) * PixelsPerPoint);
        ShowSelection();
    }

    private void ShowSelection()
    {
        DocumentSelection? selection = GetSelection(this);
        int item = Item?.Index ?? 0;
        foreach (DocumentTextBlock text in _texts)
        {
            if (selection is { IsEmpty: false } selected && selected.TryRange(item, text.Number, text.Whole.Length, out int start, out int end))
            {
                text.ShowSelected(start, end);
            }
            else
            {
                text.ShowSelected(0, 0);
            }
        }
    }

    /// <summary>
    /// The paragraph nearest to a point: down to the cell it is in, or beside, then to the closest text in that cell.
    /// Null when there is no text, as in a picture.
    /// </summary>
    /// <param name="point">In this control's coordinates; it may be outside it.</param>
    public DocumentTextBlock? TextAt(Point point) => Child is { } child ? Nearest(child, point) : null;

    private DocumentTextBlock? Nearest(Control control, Point point)
    {
        switch (control)
        {
            case DocumentTextBlock text:
                return text;
            case Border { Child: { } inside }:
                return Nearest(inside, point);
            case Panel panel:
                Point local = this.TranslatePoint(point, panel) ?? point;
                foreach (Control child in panel.Children.OrderBy(child => Away(child.Bounds.Top, child.Bounds.Bottom, local.Y)).ThenBy(child => Away(child.Bounds.Left, child.Bounds.Right, local.X)))
                {
                    if (Nearest(child, point) is { } found)
                    {
                        return found;
                    }
                }

                return null;
            default:
                return null;   // a picture, a list marker
        }
    }

    /// <summary>How far <paramref name="at"/> is from a stretch; 0 inside it.</summary>
    internal static double Away(double from, double to, double at) => Math.Max(0, Math.Max(from - at, at - to));

    private void ReleasePictures()
    {
        if (_heldFrom is not null)
        {
            foreach (DocumentImage image in _held)
            {
                _heldFrom.Release(image);
            }
        }

        _held.Clear();
        _heldFrom = null;
    }

    private Control Block(DocumentBlock block, int firstRow, int rowCount, double scale) => block switch
    {
        DocumentParagraph paragraph => Paragraph(paragraph, scale, _paragraphs++),
        DocumentTable table => Table(table, firstRow, rowCount, scale),
        DocumentImage image => Picture(image, scale),
    };

    /// <summary>The match, if it is in paragraph <paramref name="number"/> of this block.</summary>
    private DocumentFound? MatchIn(int number) =>
        GetFound(this) is { } found && ReferenceEquals(found.Item, Item) && found.Paragraph == number ? found : null;

    private Control Paragraph(DocumentParagraph paragraph, double scale, int number)
    {
        DocumentFound? found = MatchIn(number);
        int heading = Math.Clamp(paragraph.HeadingLevel, 0, HeadingSizes.Length);
        double size = (heading > 0 ? HeadingSizes[heading - 1] : DefaultSize) * scale;
        var text = new DocumentTextBlock
        {
            Number = number,
            Whole = DocumentItem.TextOf(paragraph),
            TextWrapping = TextWrapping.Wrap,
            FontSize = size,
            Foreground = Ink,
            TextAlignment = paragraph.Alignment switch
            {
                ParagraphAlignment.Center => TextAlignment.Center,
                ParagraphAlignment.End => TextAlignment.End,
                ParagraphAlignment.Justify => TextAlignment.Justify,
                _ => TextAlignment.Start,
            },
            MinHeight = size * 1.2,   // an empty paragraph is a blank line, as in Word
        };

        InlineCollection inlines = text.Inlines ??= [];
        int offset = 0;
        IBrush? highlight = found is not null && Application.Current?.TryGetResource("TcFindBrush", null, out object? brush) == true ? brush as IBrush : null;
        foreach (DocumentRun run in paragraph.Runs)
        {
            AddRun(inlines, run, size, scale, offset, found, highlight);
            offset += run.Text.Length;
        }

        _texts.Add(text);
        if (found is not null)
        {
            Matched = text;
        }

        Control content = text;
        if (paragraph.ListMarker is not null)
        {
            // Indent, marker and gap as columns, never as margins: they turn with the paragraph's direction.
            var marker = new TextBlock { Text = paragraph.ListMarker, FontSize = size, Foreground = Ink };
            var list = new Grid
            {
                ColumnDefinitions =
                [
                    new ColumnDefinition((paragraph.ListLevel + 1) * 18 * scale, GridUnitType.Pixel),
                    new ColumnDefinition(GridLength.Auto) { MinWidth = 18 * scale },
                    new ColumnDefinition(6 * scale, GridUnitType.Pixel),
                    new ColumnDefinition(1, GridUnitType.Star),
                ],
            };
            Grid.SetColumn(marker, 1);
            Grid.SetColumn(text, 3);
            list.Children.Add(marker);
            list.Children.Add(text);
            content = list;
        }

        // The paragraph's own direction: Arabic or Hebrew text starts at the right whatever the interface's language.
        content.FlowDirection = paragraph.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        // The document's spacing; where it says nothing, a little after each paragraph and more before a heading.
        double before = paragraph.SpaceBefore ?? (heading > 0 ? 10 : 0);
        double after = paragraph.SpaceAfter ?? 6;
        content.Margin = new Thickness(0, before * scale, 0, after * scale);
        return content;
    }

    /// <summary>
    /// Adds the run, which starts at <paramref name="offset"/> in its paragraph's text, split where the match in this
    /// paragraph begins and ends, if there is one. A line broken inside it stays in the text: as a line break of its
    /// own it would take two characters on Windows, and places in the text would no longer match (docs/adr/0068).
    /// </summary>
    private static void AddRun(InlineCollection inlines, DocumentRun run, double paragraphSize, double scale, int offset, DocumentFound? found, IBrush? highlight)
    {
        int from = 0;
        int stop = run.Text.Length;
        if (found is { } match && highlight is not null)
        {
            int matchStart = Math.Clamp(match.Start - offset, 0, stop);
            int matchEnd = Math.Clamp(match.Start + match.Length - offset, 0, stop);
            if (matchEnd > matchStart)
            {
                if (matchStart > from)
                {
                    inlines.Add(Styled(new Run(run.Text[from..matchStart]), run, paragraphSize, scale));
                }

                Run matched = Styled(new Run(run.Text[matchStart..matchEnd]), run, paragraphSize, scale);
                matched.Background = highlight;
                inlines.Add(matched);
                from = matchEnd;
            }
        }

        if (stop > from)
        {
            inlines.Add(Styled(new Run(run.Text[from..stop]), run, paragraphSize, scale));
        }
    }

    private static Run Styled(Run inline, DocumentRun run, double paragraphSize, double scale)
    {
        double size = run.Size > 0 ? run.Size * scale : paragraphSize;
        if ((run.Style & RunStyle.Bold) != 0)
        {
            inline.FontWeight = FontWeight.Bold;
        }

        if ((run.Style & RunStyle.Italic) != 0)
        {
            inline.FontStyle = FontStyle.Italic;
        }

        bool underline = (run.Style & RunStyle.Underline) != 0 || (run.Link is not null && run.Color is null);
        bool strikethrough = (run.Style & RunStyle.Strikethrough) != 0;
        if (underline || strikethrough)
        {
            var decorations = new TextDecorationCollection();
            if (underline)
            {
                decorations.AddRange(TextDecorations.Underline);
            }

            if (strikethrough)
            {
                decorations.AddRange(TextDecorations.Strikethrough);
            }

            inline.TextDecorations = decorations;
        }

        if ((run.Style & (RunStyle.Superscript | RunStyle.Subscript)) != 0)
        {
            inline.BaselineAlignment = (run.Style & RunStyle.Superscript) != 0 ? BaselineAlignment.Superscript : BaselineAlignment.Subscript;
            size *= 0.65;
        }

        if (size != paragraphSize)
        {
            inline.FontSize = size;
        }

        if (run.Color is uint color)
        {
            inline.Foreground = new SolidColorBrush(Color.FromRgb((byte)(color >> 16), (byte)(color >> 8), (byte)color));
        }
        else if (run.Link is not null)
        {
            inline.Foreground = LinkInk;
        }

        if ((run.Style & RunStyle.Monospace) != 0 && Application.Current?.TryGetResource("TcMonoFont", null, out object? font) == true && font is FontFamily mono)
        {
            inline.FontFamily = mono;
        }

        return inline;
    }

    private Grid Table(DocumentTable table, int firstRow, int rowCount, double scale)
    {
        int columns = DocumentItem.ColumnsOf(table);

        // The grid's widths as proportions: the table takes the column's width, as Word's "autofit to window" does.
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 6 * scale) };
        for (int column = 0; column < Math.Max(columns, 1); column++)
        {
            double width = column < table.ColumnWidths.Count && table.ColumnWidths[column] > 0 ? table.ColumnWidths[column] : 0;
            grid.ColumnDefinitions.Add(new ColumnDefinition(width > 0 ? width : 72, GridUnitType.Star));
        }

        int last = Math.Min(table.Rows.Count, firstRow + rowCount);
        for (int r = firstRow; r < last; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            int column = 0;
            foreach (DocumentTableCell cell in table.Rows[r].Cells)
            {
                if (column >= columns)
                {
                    break;
                }

                var blocks = new StackPanel();
                foreach (DocumentBlock inner in cell.Blocks)
                {
                    blocks.Children.Add(Block(inner, 0, inner.Value is DocumentTable nested ? nested.Rows.Count : 0, scale));
                }

                var border = new Border
                {
                    BorderBrush = TableLine,
                    BorderThickness = new Thickness(table.Borders ? 1 : 0),
                    Padding = new Thickness(4 * scale),
                    Child = blocks,
                };
                int span = Math.Min(Math.Max(1, cell.ColumnSpan), columns - column);
                Grid.SetRow(border, r - firstRow);
                Grid.SetColumn(border, column);
                Grid.SetColumnSpan(border, span);
                grid.Children.Add(border);
                column += span;
            }
        }

        return grid;
    }

    private DocumentPictureView Picture(DocumentImage image, double scale)
    {
        Size points = image.Width > 0 && image.Height > 0 ? new Size(image.Width, image.Height) : UnsizedPicture;
        var view = new DocumentPictureView(points * scale) { Margin = new Thickness(0, 0, 0, 6 * scale) };
        DocumentPictures? pictures = GetPictures(this);
        if (pictures is null)
        {
            return view;
        }

        if (image.Encoding is null)
        {
            view.ShowProblem(pictures.NotShown);
            return view;
        }

        _held.Add(image);
        _heldFrom = pictures;

        // Twice the width at 100 %: sharp on a 2× screen, and a little past it when zoomed.
        _ = ShowWhenDecodedAsync(view, pictures.AcquireAsync(image, (int)(points.Width * PixelsPerPoint * 2)), pictures.NotShown, Item);
        return view;
    }

    private async Task ShowWhenDecodedAsync(DocumentPictureView view, Task<Bitmap?> decoding, string notShown, DocumentItem? builtFor)
    {
        Bitmap? bitmap = await decoding;
        if (!ReferenceEquals(Item, builtFor))
        {
            return;   // built again since: the new build shows its own
        }

        if (bitmap is null)
        {
            view.ShowProblem(notShown);
        }
        else
        {
            view.Show(bitmap);
        }
    }
}
