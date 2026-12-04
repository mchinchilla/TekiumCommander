using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Testing;
using Xunit;
using static Tekium.Commander.Plugin.PptxViewer.Tests.Decks;

namespace Tekium.Commander.Plugin.PptxViewer.Tests;

/// <summary>Shapes' outlines, transforms and fills, in slide points (docs/adr/0040 §3).</summary>
public sealed class GeometryTests
{
    private const string Red = "<a:solidFill><a:srgbClr val=\"FF0000\"/></a:solidFill>";

    [Fact]
    public void AGroupsChildrenAreScaledFromItsChildSpaceOntoItsBounds()
    {
        SlideElement child = Single(PptxBytes.Slide(Group(string.Empty)));

        Assert.Equal((20, 10, 10, 10), (child.X, child.Y, child.Width, child.Height));
    }

    [Fact]
    public void AFlippedGroupMirrorsItsChildren()
    {
        SlideElement child = Single(PptxBytes.Slide(Group(" flipH=\"1\"")));

        Assert.Equal((10, 10), (child.X, child.Y));
        Assert.True(child.FlipHorizontal);
    }

    [Fact]
    public void ATurnedGroupTurnsItsChildrenAboutItsCentre()
    {
        SlideElement child = Single(PptxBytes.Slide(Group(" rot=\"5400000\"")));

        Assert.Equal(20, child.X, 6);
        Assert.Equal(20, child.Y, 6);
        Assert.Equal(90, child.Rotation);
    }

    [Fact]
    public void AChildWithTheGroupsFillTakesIt()
    {
        SlideElement child = Single(PptxBytes.Slide(Group(string.Empty, groupFill: Red, childFill: "<a:grpFill/>")));

        Assert.Equal(0xFFFF0000, Solid(child.Fill));
    }

    [Fact]
    public void AShapeKeepsItsTurnAndFlips()
    {
        SlideElement shape = Single(PptxBytes.Slide(PptxBytes.Shape(4, 0, 0, 127000, 127000, Rect + Red, transform: " rot=\"2700000\" flipV=\"1\"")));

        Assert.Equal((45, false, true), (shape.Rotation, shape.FlipHorizontal, shape.FlipVertical));
    }

    [Fact]
    public void ARectangleIsItsBoundsInPoints()
    {
        SlidePath path = Assert.Single(Single(PptxBytes.Slide(PptxBytes.Shape(4, 0, 0, 254000, 127000, Rect + Red))).Geometry!.Paths);

        Assert.Equal(
            [(PathVerb.MoveTo, 0.0, 0.0), (PathVerb.LineTo, 20, 0), (PathVerb.LineTo, 20, 10), (PathVerb.LineTo, 0, 10), (PathVerb.Close, 0, 0)],
            path.Commands.ToArray().Select(command => (command.Verb, command.X1, command.Y1)));
    }

    [Fact]
    public void APresetThatIsNotWorkedOutIsDrawnAsARectangle()
    {
        SlidePath path = Assert.Single(Single(PptxBytes.Slide(PptxBytes.Shape(4, 0, 0, 254000, 127000, Preset("irregularSeal2") + Red))).Geometry!.Paths);

        Assert.Equal([PathVerb.MoveTo, PathVerb.LineTo, PathVerb.LineTo, PathVerb.LineTo, PathVerb.Close], path.Commands.ToArray().Select(command => command.Verb));
    }

    [Fact]
    public void RoundedCornersAreCurvesAndALineIsNeverFilled()
    {
        SlidePath rounded = Assert.Single(Single(PptxBytes.Slide(PptxBytes.Shape(4, 0, 0, 254000, 127000, Preset("roundRect") + Red))).Geometry!.Paths);
        SlidePath line = Assert.Single(Single(PptxBytes.Slide(PptxBytes.Shape(4, 0, 0, 254000, 127000, Preset("line") + "<a:ln><a:solidFill><a:srgbClr val=\"000000\"/></a:solidFill></a:ln>"))).Geometry!.Paths);

        Assert.Equal(4, rounded.Commands.ToArray().Count(command => command.Verb == PathVerb.CubicTo));
        Assert.False(line.Filled);
        Assert.Equal((20, 10), (line.Commands.Span[1].X1, line.Commands.Span[1].Y1));
    }

    [Fact]
    public void AnAdjustmentChangesAPreset()
    {
        string chevron = "<a:prstGeom prst=\"chevron\"><a:avLst><a:gd name=\"adj\" fmla=\"val 25000\"/></a:avLst></a:prstGeom>";

        SlidePath path = Assert.Single(Single(PptxBytes.Slide(PptxBytes.Shape(4, 0, 0, 254000, 127000, chevron + Red))).Geometry!.Paths);

        // The point's depth is a quarter of the shorter side.
        Assert.Equal(17.5, path.Commands.Span[1].X1, 6);
    }

    [Fact]
    public void ACustomPathIsScaledFromItsOwnUnitsAndItsGuidesAreWorkedOut()
    {
        const string Custom =
            "<a:custGeom><a:avLst/><a:gdLst><a:gd name=\"half\" fmla=\"*/ w 1 2\"/></a:gdLst><a:pathLst>" +
            "<a:path w=\"100\" h=\"100\"><a:moveTo><a:pt x=\"0\" y=\"0\"/></a:moveTo><a:lnTo><a:pt x=\"100\" y=\"100\"/></a:lnTo><a:close/></a:path>" +
            "<a:path fill=\"none\" stroke=\"0\"><a:moveTo><a:pt x=\"half\" y=\"0\"/></a:moveTo><a:lnTo><a:pt x=\"half\" y=\"h\"/></a:lnTo></a:path>" +
            "</a:pathLst></a:custGeom>";

        SlideGeometry geometry = Single(PptxBytes.Slide(PptxBytes.Shape(4, 0, 0, 254000, 127000, Custom + Red))).Geometry!;

        Assert.Equal((20, 10), (geometry.Paths[0].Commands.Span[1].X1, geometry.Paths[0].Commands.Span[1].Y1));
        Assert.Equal((10, 10), (geometry.Paths[1].Commands.Span[1].X1, geometry.Paths[1].Commands.Span[1].Y1));
        Assert.Equal((false, false), (geometry.Paths[1].Filled, geometry.Paths[1].Stroked));
    }

    [Fact]
    public void AQuarterArcIsOneCurveAndAWholeTurnFour()
    {
        SlidePath quarter = new PathBuilder().MoveTo(2, 1).ArcTo(1, 1, 0, 90).Build();
        SlidePath whole = new PathBuilder().MoveTo(2, 1).ArcTo(1, 1, 0, 360).Build();

        PathCommand end = quarter.Commands.Span[^1];
        Assert.Equal((PathVerb.CubicTo, 1, 2), (end.Verb, Math.Round(end.X3, 9), Math.Round(end.Y3, 9)));
        Assert.Equal(5, whole.Commands.Length);
        Assert.Equal((2, 1), (Math.Round(whole.Commands.Span[^1].X3, 9), Math.Round(whole.Commands.Span[^1].Y3, 9)));
    }

    [Fact]
    public void AnArcsAnglesAreAsSeenNotTheEllipsesParameter()
    {
        // From the right end of an ellipse twice as wide as high, an eighth of a turn ends on the 45° ray from its centre.
        PathCommand end = new PathBuilder().MoveTo(4, 1).ArcTo(2, 1, 0, 45).Build().Commands.Span[^1];

        Assert.Equal(end.X3 - 2, end.Y3 - 1, 9);
    }

    [Fact]
    public void AnArcOfManyTurnsIsDrawnAsOne() =>
        Assert.Equal(5, new PathBuilder().MoveTo(2, 1).ArcTo(1, 1, 0, 1e12).Build().Commands.Length);

    [Theory]
    [InlineData("*/ 10 3 2", 15)]
    [InlineData("+- 10 3 2", 11)]
    [InlineData("+/ 10 2 4", 3)]
    [InlineData("?: 0 1 2", 2)]
    [InlineData("pin 0 15 10", 10)]
    [InlineData("max w h", 200)]
    [InlineData("mod 3 4 0", 5)]
    [InlineData("sin 10 5400000", 10)]
    [InlineData("at2 1 1", 2700000)]
    [InlineData("*/ 1 2 0", 0)]
    public void GuideFormulasAreWorkedOut(string formula, double expected) =>
        Assert.Equal(expected, new ShapeGuides(200, 100).Evaluate(formula), 6);

    [Fact]
    public void AGradientsStopsAreInOrderAndItsAngleInDegrees()
    {
        const string Gradient =
            "<a:gradFill><a:gsLst><a:gs pos=\"100000\"><a:srgbClr val=\"0000FF\"/></a:gs><a:gs pos=\"0\"><a:srgbClr val=\"FF0000\"/></a:gs></a:gsLst>" +
            "<a:lin ang=\"2700000\"/></a:gradFill>";

        GradientFill fill = Assert.IsType<GradientFill>(Single(PptxBytes.Slide(PptxBytes.Shape(4, 0, 0, 127000, 127000, Rect + Gradient))).Fill?.Value);

        Assert.Equal([new GradientStop(0, 0xFFFF0000), new GradientStop(1, 0xFF0000FF)], fill.Stops);
        Assert.Equal((45, false), (fill.Angle, fill.Radial));
    }

    [Fact]
    public void ARadialGradientStartsWhereItsFocusIs()
    {
        const string Gradient =
            "<a:gradFill><a:gsLst><a:gs pos=\"0\"><a:srgbClr val=\"FF0000\"/></a:gs><a:gs pos=\"100000\"><a:srgbClr val=\"0000FF\"/></a:gs></a:gsLst>" +
            "<a:path path=\"circle\"><a:fillToRect t=\"100000\" r=\"100000\"/></a:path></a:gradFill>";
        const string Centred =
            "<a:gradFill><a:gsLst><a:gs pos=\"0\"><a:srgbClr val=\"FF0000\"/></a:gs><a:gs pos=\"100000\"><a:srgbClr val=\"0000FF\"/></a:gs></a:gsLst>" +
            "<a:path path=\"circle\"><a:fillToRect l=\"50000\" t=\"50000\" r=\"50000\" b=\"50000\"/></a:path></a:gradFill>";

        GradientFill corner = Assert.IsType<GradientFill>(Single(PptxBytes.Slide(PptxBytes.Shape(4, 0, 0, 127000, 127000, Rect + Gradient))).Fill?.Value);
        GradientFill centre = Assert.IsType<GradientFill>(Single(PptxBytes.Slide(PptxBytes.Shape(4, 0, 0, 127000, 127000, Rect + Centred))).Fill?.Value);

        Assert.True(corner.Radial);
        Assert.Equal((0.0, 1.0), corner.Center);   // the bottom start corner
        Assert.Equal((0.5, 0.5), centre.Center);
    }

    [Fact]
    public void ALineHasItsWidthDashesAndArrows()
    {
        const string Line = "<a:ln w=\"38100\"><a:solidFill><a:srgbClr val=\"FF0000\"/></a:solidFill><a:prstDash val=\"dash\"/><a:tailEnd type=\"triangle\"/></a:ln>";

        SlideOutline outline = Assert.NotNull(Single(PptxBytes.Slide(PptxBytes.Shape(4, 0, 0, 127000, 127000, Rect + Line))).Outline);

        Assert.Equal((0xFFFF0000, 3.0, false, true), (outline.Color, outline.Width, outline.StartArrow, outline.EndArrow));
        Assert.Equal([4.0, 3], outline.Dashes!);
    }

    [Fact]
    public void ColourChangesWorkInLightnessAndLight()
    {
        System.Xml.Linq.XElement halfLight = System.Xml.Linq.XElement.Parse(
            "<a:srgbClr xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" val=\"808080\"><a:lumMod val=\"50000\"/></a:srgbClr>");

        Assert.Equal(0xFF404040, ColorTransform.Apply(0xFF808080, halfLight));
    }

    private const string Rect = "<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom>";

    private static string Preset(string name) => $"<a:prstGeom prst=\"{name}\"><a:avLst/></a:prstGeom>";

    /// <summary>
    /// A group at (10, 10) points, 20 wide and high, whose child space is 10 by 10 from its origin; its one child sits
    /// at (5, 0) there, 5 by 5.
    /// </summary>
    private static string Group(string transform, string groupFill = "", string childFill = Red) =>
        "<p:grpSp><p:nvGrpSpPr><p:cNvPr id=\"5\" name=\"Group\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>" +
        $"<p:grpSpPr><a:xfrm{transform}><a:off x=\"127000\" y=\"127000\"/><a:ext cx=\"254000\" cy=\"254000\"/>" +
        $"<a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"127000\" cy=\"127000\"/></a:xfrm>{groupFill}</p:grpSpPr>" +
        PptxBytes.Shape(6, 63500, 0, 63500, 63500, Rect + childFill) +
        "</p:grpSp>";
}
