using Avalonia.Media.Imaging;

namespace Tekium.Commander.App.Viewing;

/// <summary>One page drawn at some width; the view scales it until a sharper one arrives.</summary>
/// <param name="Bitmap">The pixels; the view model disposes it.</param>
/// <param name="Width">Its width in pixels.</param>
internal sealed record RenderedPage(Bitmap Bitmap, int Width);
