using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Tekium.Commander.Architecture.Tests;

/// <summary>
/// Checks one XAML document against invariants 8 (no visible literals) and 10 (direction-neutral layout).
/// Returns one line per violation: "line N: what".
/// </summary>
internal static partial class XamlRules
{
    /// <summary>Product name: brand, accepted exception to invariant 8, as the window title (and the application name).</summary>
    private const string Brand = "TekiumCommander";

    private static readonly HashSet<string> TextProperties =
        new(StringComparer.Ordinal) { "Text", "Content", "Header", "Watermark", "PlaceholderText", "ToolTip.Tip", "Title" };

    private static readonly HashSet<string> AlignmentProperties =
        new(StringComparer.Ordinal) { "HorizontalAlignment", "HorizontalContentAlignment", "TextAlignment" };

    private static readonly HashSet<string> ThicknessProperties =
        new(StringComparer.Ordinal) { "Margin", "Padding", "BorderThickness" };

    /// <summary>Elements whose text content is data (colors, geometry, font lists), not something shown as text.</summary>
    private static readonly HashSet<string> DataElements =
        new(StringComparer.Ordinal) { "Color", "StreamGeometry", "FontFamily", "Thickness", "Double", "CornerRadius" };

    public static List<string> Check(string xaml)
    {
        var problems = new List<string>();
        XDocument document = XDocument.Parse(xaml, LoadOptions.SetLineInfo);
        foreach (XElement element in document.Descendants())
        {
            foreach (XAttribute attribute in element.Attributes())
            {
                if (attribute.IsNamespaceDeclaration || attribute.Name.Namespace != XNamespace.None)
                {
                    continue;
                }

                CheckValue(element, attribute.Name.LocalName, attribute.Value, Line(attribute), problems);
            }

            if (element.Name.LocalName == "Setter"
                && element.Attribute("Property")?.Value is { } property
                && element.Attribute("Value")?.Value is { } value)
            {
                CheckValue(element, property, value, Line(element), problems);
            }

            foreach (XText text in element.Nodes().OfType<XText>())
            {
                if (!string.IsNullOrWhiteSpace(text.Value) && !DataElements.Contains(element.Name.LocalName))
                {
                    problems.Add($"line {Line(element)}: literal text '{text.Value.Trim()}' inside <{element.Name.LocalName}>");
                }
            }
        }

        return problems;
    }

    private static void CheckValue(XElement element, string property, string value, int line, List<string> problems)
    {
        if (TextProperties.Contains(property) && !IsMarkup(value) && !IsAllowedLiteral(element, property, value))
        {
            problems.Add($"line {line}: literal {property}=\"{value}\" (invariant 8: use the catalog)");
        }

        if (AlignmentProperties.Contains(property) && value is "Left" or "Right")
        {
            problems.Add($"line {line}: {property}=\"{value}\" (invariant 10: use Start/End or Stretch)");
        }

        if (ThicknessProperties.Contains(property) && !IsMarkup(value) && IsAsymmetric(value))
        {
            problems.Add($"line {line}: asymmetric {property}=\"{value}\" (invariant 10)");
        }
    }

    private static bool IsMarkup(string value) => value.Length > 0 && value[0] == '{';

    private static bool IsAllowedLiteral(XElement element, string property, string value) =>
        (property == "Title" && element.Name.LocalName == "Window" && value == Brand)
        || FunctionKey().IsMatch(value);

    /// <summary>"l,t,r,b" with l != r. One and two-value forms are symmetric by definition.</summary>
    private static bool IsAsymmetric(string value)
    {
        string[] parts = value.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 4
            && double.Parse(parts[0], CultureInfo.InvariantCulture) != double.Parse(parts[2], CultureInfo.InvariantCulture);
    }

    private static int Line(System.Xml.IXmlLineInfo info) => info.HasLineInfo() ? info.LineNumber : 0;

    /// <summary>Keyboard shortcut labels: never translated (invariant 11).</summary>
    [GeneratedRegex("^F([1-9]|1[0-2])$")]
    private static partial Regex FunctionKey();
}
