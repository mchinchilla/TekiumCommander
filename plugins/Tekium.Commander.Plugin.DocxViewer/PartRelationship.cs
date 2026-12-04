namespace Tekium.Commander.Plugin.DocxViewer;

/// <summary>One relationship of a part: what it points to and how.</summary>
/// <param name="Type">The relationship type, a URI; told apart by its last segment.</param>
/// <param name="Target">The part's name inside the package, resolved; or, when <paramref name="External"/>, the URI as written.</param>
/// <param name="External">Whether it points outside the package (a link).</param>
internal readonly record struct PartRelationship(string Type, string Target, bool External);
