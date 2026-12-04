using System.Xml.Linq;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>
/// The presentation's table styles (<c>tableStyles.xml</c>), by id. A table whose style the file does not carry is
/// drawn in the program's default, "Medium Style 2 – Accent 1" (docs/adr/0040 §3).
/// </summary>
internal sealed class TableStyles
{
    private static readonly XNamespace A = DrawingNames.A;

    private readonly Dictionary<string, XElement> _styles = new(StringComparer.OrdinalIgnoreCase);
    private readonly string? _default;

    public TableStyles(XElement? root)
    {
        _default = root?.Attribute("def")?.Value;
        foreach (XElement style in root?.Elements(A + "tblStyle") ?? [])
        {
            if (style.Attribute("styleId")?.Value is { } id)
            {
                _styles[id] = style;
            }
        }
    }

    /// <summary>The style with this id; the file's default or the program's when the id is missing or unknown.</summary>
    public XElement Find(string? id) =>
        id is not null && _styles.TryGetValue(id, out XElement? style) ? style
        : id is null && _default is not null && _styles.TryGetValue(_default, out XElement? fallback) ? fallback
        : MediumStyle2;

    /// <summary>The program's default table style, as the file would carry it.</summary>
    internal static readonly XElement MediumStyle2 = XElement.Parse(
        """
        <a:tblStyle xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" styleId="{5C22544A-7EE6-4342-B048-85BDC9FD1C3A}">
          <a:wholeTbl>
            <a:tcTxStyle><a:schemeClr val="dk1"/></a:tcTxStyle>
            <a:tcStyle>
              <a:tcBdr>
                <a:left><a:ln w="12700"><a:solidFill><a:schemeClr val="lt1"/></a:solidFill></a:ln></a:left>
                <a:right><a:ln w="12700"><a:solidFill><a:schemeClr val="lt1"/></a:solidFill></a:ln></a:right>
                <a:top><a:ln w="12700"><a:solidFill><a:schemeClr val="lt1"/></a:solidFill></a:ln></a:top>
                <a:bottom><a:ln w="12700"><a:solidFill><a:schemeClr val="lt1"/></a:solidFill></a:ln></a:bottom>
                <a:insideH><a:ln w="12700"><a:solidFill><a:schemeClr val="lt1"/></a:solidFill></a:ln></a:insideH>
                <a:insideV><a:ln w="12700"><a:solidFill><a:schemeClr val="lt1"/></a:solidFill></a:ln></a:insideV>
              </a:tcBdr>
              <a:fill><a:solidFill><a:schemeClr val="accent1"><a:tint val="20000"/></a:schemeClr></a:solidFill></a:fill>
            </a:tcStyle>
          </a:wholeTbl>
          <a:band1H>
            <a:tcStyle><a:fill><a:solidFill><a:schemeClr val="accent1"><a:tint val="40000"/></a:schemeClr></a:solidFill></a:fill></a:tcStyle>
          </a:band1H>
          <a:band1V>
            <a:tcStyle><a:fill><a:solidFill><a:schemeClr val="accent1"><a:tint val="40000"/></a:schemeClr></a:solidFill></a:fill></a:tcStyle>
          </a:band1V>
          <a:lastCol>
            <a:tcTxStyle b="on"><a:schemeClr val="lt1"/></a:tcTxStyle>
            <a:tcStyle><a:fill><a:solidFill><a:schemeClr val="accent1"/></a:solidFill></a:fill></a:tcStyle>
          </a:lastCol>
          <a:firstCol>
            <a:tcTxStyle b="on"><a:schemeClr val="lt1"/></a:tcTxStyle>
            <a:tcStyle><a:fill><a:solidFill><a:schemeClr val="accent1"/></a:solidFill></a:fill></a:tcStyle>
          </a:firstCol>
          <a:lastRow>
            <a:tcTxStyle b="on"><a:schemeClr val="lt1"/></a:tcTxStyle>
            <a:tcStyle>
              <a:tcBdr><a:top><a:ln w="38100"><a:solidFill><a:schemeClr val="lt1"/></a:solidFill></a:ln></a:top></a:tcBdr>
              <a:fill><a:solidFill><a:schemeClr val="accent1"/></a:solidFill></a:fill>
            </a:tcStyle>
          </a:lastRow>
          <a:firstRow>
            <a:tcTxStyle b="on"><a:schemeClr val="lt1"/></a:tcTxStyle>
            <a:tcStyle>
              <a:tcBdr><a:bottom><a:ln w="38100"><a:solidFill><a:schemeClr val="lt1"/></a:solidFill></a:ln></a:bottom></a:tcBdr>
              <a:fill><a:solidFill><a:schemeClr val="accent1"/></a:solidFill></a:fill>
            </a:tcStyle>
          </a:firstRow>
        </a:tblStyle>
        """);
}
