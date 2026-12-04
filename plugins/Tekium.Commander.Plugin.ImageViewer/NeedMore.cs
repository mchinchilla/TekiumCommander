namespace Tekium.Commander.Plugin.ImageViewer;

/// <summary>The headers go on past what was read: read until the file's first <paramref name="Bytes"/> are at hand.</summary>
internal readonly record struct NeedMore(int Bytes);
