using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Abstractions.Files;

/// <summary>
/// One entry, self-contained (unlike <see cref="FileEntry"/>, which needs its listing for the name): what conflicts,
/// undo and metadata copies carry around.
/// </summary>
/// <param name="Path">Where it is.</param>
/// <param name="Kind">What it is, links not followed.</param>
/// <param name="Attributes">Secondary properties.</param>
/// <param name="Size">Bytes. Zero for directories.</param>
/// <param name="LastWriteUtcTicks">Last write time, UTC ticks.</param>
/// <param name="UnixMode">Permission bits (<c>st_mode &amp; 07777</c>), or <c>null</c> where the provider has none.</param>
/// <param name="Identity">Which file this is, or <c>null</c> where the provider cannot tell.</param>
public readonly record struct EntrySnapshot(
    VfsPath Path,
    FileEntryKind Kind,
    FileEntryAttributes Attributes,
    long Size,
    long LastWriteUtcTicks,
    int? UnixMode,
    EntryIdentity? Identity);
