using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations.Search;

/// <summary>
/// Where a search puts what it finds (docs/adr/0059). Called from many threads at once, never on the UI thread: an
/// implementation collects, and the UI takes what was collected at its own pace.
/// </summary>
internal interface ISearchSink
{
    void Found(VfsPath path, bool isDirectory);
}
