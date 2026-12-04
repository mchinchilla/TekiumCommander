using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>
/// What a part says about a fill: nothing (it comes from the layout, the master or the shape's style), no fill, or a
/// fill.
/// </summary>
/// <param name="Specified">Whether the part says anything.</param>
/// <param name="Fill">The fill; null for none.</param>
internal readonly record struct FillChoice(bool Specified, SlideFill? Fill)
{
    public static FillChoice Unspecified => default;

    public static FillChoice NoFill => new(true, null);
}
