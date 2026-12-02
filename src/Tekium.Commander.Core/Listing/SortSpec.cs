namespace Tekium.Commander.Core.Listing;

/// <summary>Ordering of a panel. Directories always come first; ties fall back to the name, ascending.</summary>
internal readonly record struct SortSpec(SortColumn Column, bool Descending)
{
    public static SortSpec ByName { get; } = new(SortColumn.Name, false);
}
