namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>
/// A group's transform, in English metric units: its children's coordinates (<c>chOff</c>, <c>chExt</c>) map onto its
/// bounds, which it may turn and flip about their centre.
/// </summary>
internal readonly record struct GroupFrame(
    double X, double Y, double Width, double Height,
    double ChildX, double ChildY, double ChildWidth, double ChildHeight,
    double Rotation, bool FlipHorizontal, bool FlipVertical)
{
    /// <summary>A child's bounds and turn, from the group's child coordinates to the group's parent's.</summary>
    public Placement Apply(Placement child)
    {
        double scaleX = ChildWidth > 0 ? Width / ChildWidth : 1;
        double scaleY = ChildHeight > 0 ? Height / ChildHeight : 1;
        double width = child.Width * scaleX;
        double height = child.Height * scaleY;
        double centerX = X + ((child.X - ChildX) * scaleX) + (width / 2);
        double centerY = Y + ((child.Y - ChildY) * scaleY) + (height / 2);
        double rotation = child.Rotation;
        bool flipH = child.FlipHorizontal;
        bool flipV = child.FlipVertical;
        double groupX = X + (Width / 2);
        double groupY = Y + (Height / 2);
        if (FlipHorizontal)
        {
            centerX = (2 * groupX) - centerX;
            flipH = !flipH;
            rotation = -rotation;
        }

        if (FlipVertical)
        {
            centerY = (2 * groupY) - centerY;
            flipV = !flipV;
            rotation = -rotation;
        }

        if (Rotation != 0)
        {
            double radians = Rotation * Math.PI / 180;
            double dx = centerX - groupX;
            double dy = centerY - groupY;
            centerX = groupX + (dx * Math.Cos(radians)) - (dy * Math.Sin(radians));
            centerY = groupY + (dx * Math.Sin(radians)) + (dy * Math.Cos(radians));
            rotation += Rotation;
        }

        return new Placement(centerX - (width / 2), centerY - (height / 2), width, height, rotation, flipH, flipV);
    }
}
