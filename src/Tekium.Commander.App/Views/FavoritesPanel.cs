using Avalonia;
using Avalonia.Controls;

namespace Tekium.Commander.App.Views;

/// <summary>
/// The favorites bar's row (docs/adr/0056): one line, in order, only the chips that fit whole; the rest are not shown
/// and <see cref="Overflowing"/> says so, for the » button that lists them all. Never a second line, never a cut chip.
/// Laid out in reading order: a right-to-left window mirrors it as it does every panel.
/// </summary>
internal sealed class FavoritesPanel : Panel
{
    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<FavoritesPanel, double>(nameof(Spacing), 4);

    public static readonly DirectProperty<FavoritesPanel, bool> OverflowingProperty =
        AvaloniaProperty.RegisterDirect<FavoritesPanel, bool>(nameof(Overflowing), panel => panel.Overflowing);

    private bool _overflowing;

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <summary>Some chips did not fit.</summary>
    public bool Overflowing
    {
        get => _overflowing;
        private set => SetAndRaise(OverflowingProperty, ref _overflowing, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = 0;
        double height = 0;
        var unbounded = new Size(double.PositiveInfinity, availableSize.Height);
        foreach (Control child in Children)
        {
            child.Measure(unbounded);
            if (width + child.DesiredSize.Width > availableSize.Width)
            {
                // Measured all the same: the next layout may have the room.
                height = Math.Max(height, child.DesiredSize.Height);
                continue;
            }

            width += child.DesiredSize.Width + Spacing;
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new Size(Math.Max(0, Math.Min(width - Spacing, availableSize.Width)), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        bool full = false;
        foreach (Control child in Children)
        {
            double width = child.DesiredSize.Width;
            if (full || x + width > finalSize.Width)
            {
                full = true;
                child.Arrange(default);   // not shown: no room, and nothing to hit
                continue;
            }

            child.Arrange(new Rect(x, 0, width, finalSize.Height));
            x += width + Spacing;
        }

        Overflowing = full;
        return finalSize;
    }
}
