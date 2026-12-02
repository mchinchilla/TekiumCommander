using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.FileSystem.Reading;

/// <summary>
/// Portable reader over <see cref="System.IO.Enumeration.FileSystemEnumerator{TResult}"/>: Linux, Windows, and the
/// macOS fallback for volumes without bulk attributes. On Windows metadata comes free with the enumeration; on Linux
/// each entry costs a stat.
/// </summary>
internal sealed class EnumeratorDirectoryReader : IDirectoryReader
{
    private const int CancellationCheckMask = 1023;

    public ListResult Read(VfsPath path, CancellationToken cancellationToken)
    {
        using var builder = new DirectoryListingBuilder();
        using var enumerator = new CollectingEnumerator(path.Path, builder);
        int seen = 0;
        while (enumerator.MoveNext())
        {
            if ((++seen & CancellationCheckMask) == 0 && cancellationToken.IsCancellationRequested)
            {
                return new Cancelled();
            }
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return new Cancelled();
        }

        if (enumerator.OpenError is int openError)
        {
            return OpenErrors.Classify(path, openError);
        }

        return enumerator.ReadError is int readError
            ? new Incomplete(builder.Build(path), readError)
            : new Listed(builder.Build(path));
    }
}
