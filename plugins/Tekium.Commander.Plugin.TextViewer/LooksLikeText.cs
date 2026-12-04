namespace Tekium.Commander.Plugin.TextViewer;

/// <summary>The bytes read as text.</summary>
/// <param name="Format">In which encoding.</param>
internal readonly record struct LooksLikeText(TextFormat Format);
