using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.FileSystem.Reading;

/// <summary>
/// Portable reader over <see cref="System.IO.Enumeration.FileSystemEnumerator{TResult}"/>: Linux, Windows, and the
/// macOS fallback for volumes without bulk attributes. On Windows metadata comes free with the enumeration; on Linux
/// each entry costs a stat. With <paramref name="namesOnly"/> it reads names and directory-ness without any stat.
/// </summary>
internal sealed class EnumeratorDirectoryReader(bool namesOnly = false) : IDirectoryReader
{
    private const int CancellationCheckMask = 1023;

    public ListResult Read(VfsPath path, CancellationToken cancellationToken)
    {
        using var builder = new DirectoryListingBuilder();
        using var enumerator = new CollectingEnumerator(path.Path, builder, namesOnly);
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

        if (enumerator.ReadError is int readError)
        {
            // Nothing read: not a partial listing but a failed open. On Windows a file opens fine as a directory
            // handle (CreateFile) and the error only surfaces on the first read, with a code that does not say
            // "not a directory"; checking the path itself is reliable on every OS. Error path only.
            if (builder.Count == 0)
            {
                return File.Exists(path.Path) ? new NotADirectory(path) : OpenErrors.Classify(path, readError);
            }

            return new Incomplete(builder.Build(path), readError);
        }

        return new Listed(builder.Build(path));
    }
}
