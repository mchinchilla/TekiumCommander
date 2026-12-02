using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Plugin.Archives;

/// <summary>The archive's index, plus an open handle when content is to be read; the receiver disposes it.</summary>
internal readonly record struct ArchiveOpened<T>(ArchiveIndex<T> Index, IRandomAccessReadHandle? Handle)
    where T : struct;
