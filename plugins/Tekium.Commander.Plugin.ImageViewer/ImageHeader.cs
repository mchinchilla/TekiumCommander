using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.ImageViewer;

/// <summary>What the headers say: the stored size and how to turn it upright.</summary>
internal readonly record struct ImageHeader(int Width, int Height, ImageOrientation Orientation);
