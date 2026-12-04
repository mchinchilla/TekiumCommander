namespace Tekium.Commander.Testing;

/// <summary>One slide of a presentation written by hand for <see cref="PptxBytes"/>.</summary>
/// <param name="Shapes">The children of its <c>spTree</c>, after the group properties.</param>
public sealed record PptxSlide(string Shapes)
{
    /// <summary>Attributes of its <c>sld</c> element (<c>show="0"</c>, <c>showMasterSp="0"</c>).</summary>
    public string Attributes { get; init; } = string.Empty;

    /// <summary>Its <c>p:bg</c> element, or nothing to inherit the layout's.</summary>
    public string Background { get; init; } = string.Empty;

    /// <summary>Its <c>p:clrMapOvr</c> element, or nothing.</summary>
    public string ColorMapOverride { get; init; } = string.Empty;

    /// <summary>The text of its notes page, or null for none.</summary>
    public string? Notes { get; init; }

    /// <summary>More relationships from the slide: pictures, links, a diagram's parts.</summary>
    public IReadOnlyList<(string Id, string Type, string Target)> Relationships { get; init; } = [];
}
