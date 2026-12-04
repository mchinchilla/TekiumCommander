using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Archives.Library;

/// <summary>One entry as the library lists it, gathered on its thread and indexed on the caller's (docs/adr/0043 §5).</summary>
/// <param name="Key">The stored name.</param>
/// <param name="Kind">File, folder or link.</param>
/// <param name="Size">Content length.</param>
/// <param name="LastWriteUtcTicks">Its time in UTC ticks; 0 when it has none.</param>
/// <param name="UnixMode">Permission bits, when the archive keeps them.</param>
/// <param name="Data">What reading it needs.</param>
/// <param name="Kept">False for an entry that is not content (a 7z deletion marker): left out of the tree.</param>
internal readonly record struct LibraryEntry(string Key, FileEntryKind Kind, long Size, long LastWriteUtcTicks, int? UnixMode, LibraryEntryData Data, bool Kept)
{
    /// <summary>
    /// A time as UTC ticks, whatever kind the library gave it: 7z's are converted to local time, a RAR 4 DOS time is
    /// local and unspecified, RAR 5's are UTC. A time that is local is taken as local here, as the zip reader does.
    /// </summary>
    public static long Ticks(DateTime? time) => time switch
    {
        null => 0,
        { Kind: DateTimeKind.Utc } utc => utc.Ticks,
        { Kind: DateTimeKind.Local } local => local.ToUniversalTime().Ticks,
        { } unspecified => DateTime.SpecifyKind(unspecified, DateTimeKind.Local).ToUniversalTime().Ticks,
    };
}
