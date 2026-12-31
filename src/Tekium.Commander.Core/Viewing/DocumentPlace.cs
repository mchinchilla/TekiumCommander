namespace Tekium.Commander.Core.Viewing;

/// <summary>A place between two characters of a formatted document. Places compare in reading order.</summary>
/// <param name="Item">The row of the document's view, from 0.</param>
/// <param name="Paragraph">Which paragraph of the row, as <see cref="DocumentItem.CollectParagraphs"/> counts them.</param>
/// <param name="Index">Where in the paragraph's text; past its end is its end.</param>
internal readonly record struct DocumentPlace(int Item, int Paragraph, int Index) : IComparable<DocumentPlace>
{
    /// <summary>The end of any document.</summary>
    public static readonly DocumentPlace End = new(int.MaxValue, int.MaxValue, int.MaxValue);

    public static bool operator <(DocumentPlace one, DocumentPlace other) => one.CompareTo(other) < 0;

    public static bool operator >(DocumentPlace one, DocumentPlace other) => one.CompareTo(other) > 0;

    public static bool operator <=(DocumentPlace one, DocumentPlace other) => one.CompareTo(other) <= 0;

    public static bool operator >=(DocumentPlace one, DocumentPlace other) => one.CompareTo(other) >= 0;

    public int CompareTo(DocumentPlace other) =>
        Item != other.Item ? Item.CompareTo(other.Item)
        : Paragraph != other.Paragraph ? Paragraph.CompareTo(other.Paragraph)
        : Index.CompareTo(other.Index);
}
