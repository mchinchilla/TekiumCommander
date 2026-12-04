using System.Xml.Linq;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>An element's bounds in English metric units, its turn in degrees, and its flips: an <c>xfrm</c>.</summary>
internal readonly record struct Placement(double X, double Y, double Width, double Height, double Rotation, bool FlipHorizontal, bool FlipVertical)
{
    /// <summary>An <c>xfrm</c>; null when it has no offset and extent.</summary>
    public static Placement? Read(XElement? transform)
    {
        XElement? offset = transform?.Element(DrawingNames.A + "off");
        XElement? extent = transform?.Element(DrawingNames.A + "ext");
        if (offset is null || extent is null)
        {
            return null;
        }

        return new Placement(
            Emu.Long(offset, "x") ?? 0,
            Emu.Long(offset, "y") ?? 0,
            Math.Max(0, Emu.Long(extent, "cx") ?? 0),
            Math.Max(0, Emu.Long(extent, "cy") ?? 0),
            Emu.Degrees(transform, "rot") ?? 0,
            Emu.Flag(transform, "flipH") ?? false,
            Emu.Flag(transform, "flipV") ?? false);
    }
}
