using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Archives;

/// <summary>
/// One file, folder or link of an archive's tree. Folders exist even when the archive only implies them ("a/b.txt").
/// Its name lives in <see cref="ArchiveIndex{T}"/>'s shared buffer; its children are a contiguous range there too.
/// </summary>
/// <typeparam name="T">What the format needs to read the entry's content; default for folders.</typeparam>
internal readonly record struct ArchiveNode<T>(
    int NameOffset,
    int NameLength,
    int Parent,
    FileEntryKind Kind,
    long Size,
    long LastWriteUtcTicks,
    int? UnixMode,
    T Data)
    where T : struct
{
    public int FirstChild { get; init; }

    public int ChildCount { get; init; }
}
