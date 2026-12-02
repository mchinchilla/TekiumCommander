namespace Tekium.Commander.Plugin.Archives;

/// <summary>The archive's directory (or headers) was read.</summary>
internal readonly record struct ArchiveParsed<T>(ArchiveIndex<T> Index)
    where T : struct;
