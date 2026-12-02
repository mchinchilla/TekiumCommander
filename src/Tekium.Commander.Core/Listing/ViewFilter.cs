namespace Tekium.Commander.Core.Listing;

/// <summary>What a panel hides. The name pattern applies to files only: directories stay navigable.</summary>
internal sealed record ViewFilter(bool ShowHidden, NamePattern Pattern)
{
    public static ViewFilter Default { get; } = new(false, NamePattern.All);
}
