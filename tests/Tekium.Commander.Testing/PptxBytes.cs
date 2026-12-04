using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Tekium.Commander.Testing;

/// <summary>
/// Presentations written by hand: a zip with the parts a presentation program writes — one master, one layout, a
/// theme, and the slides — each given as the children of its shape tree.
/// </summary>
public static class PptxBytes
{
    /// <summary>The presentation part's content type, as presentation programs write it.</summary>
    public const string PresentationContentType = "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml";

    /// <summary>Relationship types, as transitional files write them.</summary>
    public const string Types = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <summary>The master's placeholders: a title and a body, where the program puts them on a 4:3 slide.</summary>
    public const string MasterShapes =
        "<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"Title\"/><p:cNvSpPr/><p:nvPr><p:ph type=\"title\"/></p:nvPr></p:nvSpPr>" +
        "<p:spPr><a:xfrm><a:off x=\"457200\" y=\"274638\"/><a:ext cx=\"8229600\" cy=\"1143000\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr>" +
        "<p:txBody><a:bodyPr anchor=\"ctr\"/><a:lstStyle/><a:p><a:r><a:t>Master title</a:t></a:r></a:p></p:txBody></p:sp>" +
        "<p:sp><p:nvSpPr><p:cNvPr id=\"3\" name=\"Body\"/><p:cNvSpPr/><p:nvPr><p:ph type=\"body\" idx=\"1\"/></p:nvPr></p:nvSpPr>" +
        "<p:spPr><a:xfrm><a:off x=\"457200\" y=\"1600200\"/><a:ext cx=\"8229600\" cy=\"4525963\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr>" +
        "<p:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:t>Master text</a:t></a:r></a:p></p:txBody></p:sp>";

    /// <summary>The master's text styles: a 44-point centred title, a bulleted 32-point body with a 28-point second level.</summary>
    public const string TextStyles =
        "<p:txStyles>" +
        "<p:titleStyle><a:lvl1pPr algn=\"ctr\"><a:defRPr sz=\"4400\"><a:solidFill><a:schemeClr val=\"tx1\"/></a:solidFill><a:latin typeface=\"+mj-lt\"/></a:defRPr></a:lvl1pPr></p:titleStyle>" +
        "<p:bodyStyle>" +
        "<a:lvl1pPr marL=\"342900\" indent=\"-342900\"><a:buFont typeface=\"Arial\"/><a:buChar char=\"•\"/><a:defRPr sz=\"3200\"><a:solidFill><a:schemeClr val=\"tx1\"/></a:solidFill></a:defRPr></a:lvl1pPr>" +
        "<a:lvl2pPr marL=\"742950\" indent=\"-285750\"><a:buFont typeface=\"Arial\"/><a:buChar char=\"–\"/><a:defRPr sz=\"2800\"/></a:lvl2pPr>" +
        "</p:bodyStyle>" +
        "<p:otherStyle><a:lvl1pPr><a:defRPr sz=\"1800\"/></a:lvl1pPr></p:otherStyle>" +
        "</p:txStyles>";

    /// <summary>The layout's placeholders: a title and a body, placed and styled by the master.</summary>
    public const string LayoutShapes =
        "<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"Title\"/><p:cNvSpPr/><p:nvPr><p:ph type=\"title\"/></p:nvPr></p:nvSpPr><p:spPr/>" +
        "<p:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:t>Layout title</a:t></a:r></a:p></p:txBody></p:sp>" +
        "<p:sp><p:nvSpPr><p:cNvPr id=\"3\" name=\"Content\"/><p:cNvSpPr/><p:nvPr><p:ph idx=\"1\"/></p:nvPr></p:nvSpPr><p:spPr/>" +
        "<p:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:t>Layout text</a:t></a:r></a:p></p:txBody></p:sp>";

    /// <summary>The master's background: the theme's first background style in the scheme's first background colour.</summary>
    public const string MasterBackground = "<p:bg><p:bgRef idx=\"1001\"><a:schemeClr val=\"bg1\"/></p:bgRef></p:bg>";

    private const string P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string StrictP = "http://purl.oclc.org/ooxml/presentationml/main";
    private const string StrictA = "http://purl.oclc.org/ooxml/drawingml/main";
    private const string StrictR = "http://purl.oclc.org/ooxml/officeDocument/relationships";
    private const string Header = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";

    /// <summary>A presentation.</summary>
    /// <param name="slides">Its slides, in order.</param>
    /// <param name="masterShapes">The children of the master's shape tree.</param>
    /// <param name="layoutShapes">The children of the layout's shape tree.</param>
    /// <param name="layoutAttributes">Attributes of the layout's root (<c>showMasterSp="0"</c>).</param>
    /// <param name="layoutBackground">The layout's <c>p:bg</c>, or nothing.</param>
    /// <param name="textStyles">The master's <c>p:txStyles</c>.</param>
    /// <param name="masterBackground">The master's <c>p:bg</c>.</param>
    /// <param name="colorMap">Attributes of the master's <c>p:clrMap</c>.</param>
    /// <param name="theme">A whole theme part.</param>
    /// <param name="tableStyles">A whole table styles part, or null for none.</param>
    /// <param name="parts">More parts, by their names in the package (<c>ppt/media/image1.png</c>).</param>
    /// <param name="size">Attributes of <c>p:sldSz</c>, or nothing for none.</param>
    /// <param name="defaultTextStyle">The presentation's <c>p:defaultTextStyle</c>, or nothing.</param>
    /// <param name="mainContentType">The presentation part's content type.</param>
    /// <param name="strict">Written in the strict namespaces.</param>
    public static byte[] Presentation(
        IReadOnlyList<PptxSlide> slides,
        string masterShapes = MasterShapes,
        string layoutShapes = LayoutShapes,
        string layoutAttributes = "",
        string layoutBackground = "",
        string textStyles = TextStyles,
        string masterBackground = MasterBackground,
        string colorMap = "bg1=\"lt1\" tx1=\"dk1\" bg2=\"lt2\" tx2=\"dk2\" accent1=\"accent1\" accent2=\"accent2\" accent3=\"accent3\" accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" hlink=\"hlink\" folHlink=\"folHlink\"",
        string? theme = null,
        string? tableStyles = null,
        IReadOnlyList<(string Name, byte[] Content)>? parts = null,
        string size = "cx=\"9144000\" cy=\"6858000\"",
        string defaultTextStyle = "",
        string mainContentType = PresentationContentType,
        bool strict = false)
    {
        ArgumentNullException.ThrowIfNull(slides);
        ArgumentNullException.ThrowIfNull(size);
        string declarations = strict
            ? $"xmlns:p=\"{StrictP}\" xmlns:a=\"{StrictA}\" xmlns:r=\"{StrictR}\""
            : $"xmlns:p=\"{P}\" xmlns:a=\"{A}\" xmlns:r=\"{R}\"";
        string types = strict ? StrictR : Types;
        string tree = "<p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/>";

        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml",
                Header + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                "<Default Extension=\"png\" ContentType=\"image/png\"/>" +
                $"<Override PartName=\"/ppt/presentation.xml\" ContentType=\"{mainContentType}\"/></Types>");
            Add(zip, "_rels/.rels", Relationships((("rId1", $"{types}/officeDocument", "ppt/presentation.xml"))));

            var list = new StringBuilder();
            var relationships = new List<(string, string, string)>
            {
                ("rIdMaster", $"{types}/slideMaster", "slideMasters/slideMaster1.xml"),
                ("rIdTheme", $"{types}/theme", "theme/theme1.xml"),
            };
            for (int i = 0; i < slides.Count; i++)
            {
                PptxSlide slide = slides[i];
                int n = i + 1;
                list.Append(CultureInfo.InvariantCulture, $"<p:sldId id=\"{255 + n}\" r:id=\"rIdSlide{n}\"/>");
                relationships.Add(($"rIdSlide{n}", $"{types}/slide", $"slides/slide{n}.xml"));
                Add(zip, $"ppt/slides/slide{n}.xml",
                    Header + $"<p:sld {declarations} {slide.Attributes}><p:cSld>{slide.Background}<p:spTree>{tree}{slide.Shapes}</p:spTree></p:cSld>{slide.ColorMapOverride}</p:sld>");
                List<(string, string, string)> own = [("rIdLayout", $"{types}/slideLayout", "../slideLayouts/slideLayout1.xml")];
                if (slide.Notes is { } notes)
                {
                    own.Add(("rIdNotes", $"{types}/notesSlide", $"../notesSlides/notesSlide{n}.xml"));
                    Add(zip, $"ppt/notesSlides/notesSlide{n}.xml",
                        Header + $"<p:notes {declarations}><p:cSld><p:spTree>{tree}" +
                        Placeholder(2, "sldImg", null, null) + Placeholder(3, "body", 1, notes) +
                        "</p:spTree></p:cSld></p:notes>");
                }

                own.AddRange(slide.Relationships);
                Add(zip, $"ppt/slides/_rels/slide{n}.xml.rels", Relationships([.. own]));
            }

            if (tableStyles is not null)
            {
                relationships.Add(("rIdTableStyles", $"{types}/tableStyles", "tableStyles.xml"));
                Add(zip, "ppt/tableStyles.xml", tableStyles);
            }

            Add(zip, "ppt/presentation.xml",
                Header + $"<p:presentation {declarations}>" +
                "<p:sldMasterIdLst><p:sldMasterId id=\"2147483648\" r:id=\"rIdMaster\"/></p:sldMasterIdLst>" +
                $"<p:sldIdLst>{list}</p:sldIdLst>" +
                (size.Length == 0 ? string.Empty : $"<p:sldSz {size}/>") +
                $"<p:notesSz cx=\"6858000\" cy=\"9144000\"/>{defaultTextStyle}</p:presentation>");
            Add(zip, "ppt/_rels/presentation.xml.rels", Relationships([.. relationships]));

            Add(zip, "ppt/slideMasters/slideMaster1.xml",
                Header + $"<p:sldMaster {declarations}><p:cSld>{masterBackground}<p:spTree>{tree}{masterShapes}</p:spTree></p:cSld>" +
                $"<p:clrMap {colorMap}/>" +
                "<p:sldLayoutIdLst><p:sldLayoutId id=\"2147483649\" r:id=\"rIdLayout\"/></p:sldLayoutIdLst>" +
                $"{textStyles}</p:sldMaster>");
            Add(zip, "ppt/slideMasters/_rels/slideMaster1.xml.rels", Relationships(
                ("rIdLayout", $"{types}/slideLayout", "../slideLayouts/slideLayout1.xml"),
                ("rIdTheme", $"{types}/theme", "../theme/theme1.xml")));
            Add(zip, "ppt/slideLayouts/slideLayout1.xml",
                Header + $"<p:sldLayout {declarations} {layoutAttributes}><p:cSld>{layoutBackground}<p:spTree>{tree}{layoutShapes}</p:spTree></p:cSld></p:sldLayout>");
            Add(zip, "ppt/slideLayouts/_rels/slideLayout1.xml.rels", Relationships(
                ("rIdMaster", $"{types}/slideMaster", "../slideMasters/slideMaster1.xml")));
            Add(zip, "ppt/theme/theme1.xml", theme ?? Theme(strict));

            foreach ((string name, byte[] content) in parts ?? [])
            {
                using Stream stream = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
                stream.Write(content);
            }
        }

        return output.ToArray();
    }

    /// <summary>One slide with these shapes.</summary>
    public static byte[] Slide(string shapes) => Presentation([new PptxSlide(shapes)]);

    /// <summary>A shape that is no placeholder: its bounds in English metric units, its <c>spPr</c> children after the transform, its text.</summary>
    public static string Shape(int id, long x, long y, long width, long height, string properties = "<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom>", string? text = null, string style = "", string transform = "") =>
        $"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"Shape {id}\"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr>" +
        $"<p:spPr><a:xfrm{transform}><a:off x=\"{x}\" y=\"{y}\"/><a:ext cx=\"{width}\" cy=\"{height}\"/></a:xfrm>{properties}</p:spPr>" +
        style +
        (text is null ? string.Empty : Body(text)) +
        "</p:sp>";

    /// <summary>A placeholder of a type and index, with no bounds of its own unless <paramref name="properties"/> gives them.</summary>
    public static string Placeholder(int id, string? type, long? index, string? text, string properties = "") =>
        $"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"Placeholder {id}\"/><p:cNvSpPr/><p:nvPr><p:ph" +
        (type is null ? string.Empty : $" type=\"{type}\"") +
        (index is null ? string.Empty : string.Create(CultureInfo.InvariantCulture, $" idx=\"{index}\"")) +
        $"/></p:nvPr></p:nvSpPr><p:spPr>{properties}</p:spPr>" +
        (text is null ? string.Empty : Body(text)) +
        "</p:sp>";

    /// <summary>
    /// A text body: <paramref name="text"/> is its paragraphs when it starts with an element (<c>&lt;a:p&gt;</c>, or a
    /// <c>&lt;a:bodyPr&gt;</c> first), one paragraph of one run otherwise.
    /// </summary>
    public static string Body(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.StartsWith("<a:bodyPr", StringComparison.Ordinal))
        {
            return $"<p:txBody>{text}</p:txBody>";
        }

        string paragraphs = text.Length > 0 && text[0] == '<' ? text : Paragraph(text);
        return $"<p:txBody><a:bodyPr/><a:lstStyle/>{paragraphs}</p:txBody>";
    }

    /// <summary>One paragraph of one run.</summary>
    public static string Paragraph(string text, string runProperties = "", string paragraphProperties = "") =>
        $"<a:p>{paragraphProperties}<a:r><a:rPr lang=\"en-US\" {runProperties}/><a:t xml:space=\"preserve\">{text}</a:t></a:r></a:p>";

    /// <summary>A theme: the program's 2007 colours and fonts, and its fill, line and background styles.</summary>
    public static string Theme(bool strict = false) =>
        Header + $"<a:theme xmlns:a=\"{(strict ? StrictA : A)}\" name=\"Test\"><a:themeElements>" +
        "<a:clrScheme name=\"Test\">" +
        "<a:dk1><a:sysClr val=\"windowText\" lastClr=\"000000\"/></a:dk1><a:lt1><a:sysClr val=\"window\" lastClr=\"FFFFFF\"/></a:lt1>" +
        "<a:dk2><a:srgbClr val=\"1F497D\"/></a:dk2><a:lt2><a:srgbClr val=\"EEECE1\"/></a:lt2>" +
        "<a:accent1><a:srgbClr val=\"4F81BD\"/></a:accent1><a:accent2><a:srgbClr val=\"C0504D\"/></a:accent2>" +
        "<a:accent3><a:srgbClr val=\"9BBB59\"/></a:accent3><a:accent4><a:srgbClr val=\"8064A2\"/></a:accent4>" +
        "<a:accent5><a:srgbClr val=\"4BACC6\"/></a:accent5><a:accent6><a:srgbClr val=\"F79646\"/></a:accent6>" +
        "<a:hlink><a:srgbClr val=\"0000FF\"/></a:hlink><a:folHlink><a:srgbClr val=\"800080\"/></a:folHlink>" +
        "</a:clrScheme>" +
        "<a:fontScheme name=\"Test\"><a:majorFont><a:latin typeface=\"Calibri\"/></a:majorFont><a:minorFont><a:latin typeface=\"Courier New\"/></a:minorFont></a:fontScheme>" +
        "<a:fmtScheme name=\"Test\">" +
        "<a:fillStyleLst><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>" +
        "<a:gradFill><a:gsLst><a:gs pos=\"0\"><a:schemeClr val=\"phClr\"><a:tint val=\"50000\"/></a:schemeClr></a:gs><a:gs pos=\"100000\"><a:schemeClr val=\"phClr\"/></a:gs></a:gsLst><a:lin ang=\"5400000\"/></a:gradFill>" +
        "<a:solidFill><a:schemeClr val=\"phClr\"><a:shade val=\"50000\"/></a:schemeClr></a:solidFill></a:fillStyleLst>" +
        "<a:lnStyleLst><a:ln w=\"9525\"><a:solidFill><a:schemeClr val=\"phClr\"><a:shade val=\"95000\"/></a:schemeClr></a:solidFill></a:ln>" +
        "<a:ln w=\"25400\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:ln>" +
        "<a:ln w=\"38100\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:ln></a:lnStyleLst>" +
        "<a:effectStyleLst/>" +
        "<a:bgFillStyleLst><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>" +
        "<a:gradFill><a:gsLst><a:gs pos=\"0\"><a:schemeClr val=\"phClr\"/></a:gs><a:gs pos=\"100000\"><a:schemeClr val=\"phClr\"><a:shade val=\"30000\"/></a:schemeClr></a:gs></a:gsLst><a:path path=\"circle\"/></a:gradFill>" +
        "<a:solidFill><a:schemeClr val=\"phClr\"><a:shade val=\"20000\"/></a:schemeClr></a:solidFill></a:bgFillStyleLst>" +
        "</a:fmtScheme></a:themeElements></a:theme>";

    private static string Relationships(params (string Id, string Type, string Target)[] relationships)
    {
        var builder = new StringBuilder(Header + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
        foreach ((string id, string type, string target) in relationships)
        {
            string mode = target.Contains("://", StringComparison.Ordinal) ? " TargetMode=\"External\"" : string.Empty;
            builder.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"{id}\" Type=\"{type}\" Target=\"{target}\"{mode}/>");
        }

        return builder.Append("</Relationships>").ToString();
    }

    private static void Add(ZipArchive zip, string name, string content)
    {
        using Stream stream = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        stream.Write(Encoding.UTF8.GetBytes(content));
    }
}
