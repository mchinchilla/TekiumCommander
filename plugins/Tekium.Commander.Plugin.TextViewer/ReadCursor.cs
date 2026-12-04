namespace Tekium.Commander.Plugin.TextViewer;

/// <summary>
/// Who reads, for a file read only in order: the index walks forward through the whole file while the view reads near
/// what is on screen. Each keeps its own position, so neither sends the other back to the start (docs/adr/0035 §5).
/// </summary>
internal enum ReadCursor
{
    Index,
    Lines,
}
