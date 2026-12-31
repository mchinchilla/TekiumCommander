namespace Tekium.Commander.Core.Search;

/// <summary>A place between two characters of a paged document: the page, from 0, and where in its text.</summary>
internal readonly record struct PagePlace(int Page, int Index);
