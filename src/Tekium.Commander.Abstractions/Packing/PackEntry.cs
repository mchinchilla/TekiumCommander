namespace Tekium.Commander.Abstractions.Packing;

/// <summary>An entry as it goes into an archive (docs/adr/0042).</summary>
/// <param name="Name">
/// Its path inside the archive: names joined with '/', never starting with one, no "." or ".." among them.
/// </param>
/// <param name="Size">A file's length in bytes; 0 for a folder.</param>
/// <param name="LastWriteUtcTicks">Last write time, UTC ticks; 0 when unknown.</param>
/// <param name="UnixMode">Permission bits (0o755), when the source has them; formats that keep them do.</param>
public readonly record struct PackEntry(string Name, long Size, long LastWriteUtcTicks, int? UnixMode);
