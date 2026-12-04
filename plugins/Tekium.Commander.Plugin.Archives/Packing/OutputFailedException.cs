using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Plugin.Archives.Packing;

/// <summary>
/// A write of the archive that did not complete, carried through the <see cref="Stream"/> API of the zip and gzip
/// writers: thrown by <see cref="OutputStream"/>, turned back into its result by the archive writers (invariant 3).
/// Never leaves the plugin.
/// </summary>
[SuppressMessage(
    "Design",
    "CA1064:Exceptions should be public",
    Justification = "Thrown and caught inside this plugin only, to cross a Stream API; never seen by the host.")]
internal sealed class OutputFailedException : Exception
{
    public OutputFailedException()
    {
    }

    public OutputFailedException(string message)
        : base(message)
    {
    }

    public OutputFailedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public OutputFailedException(WriteResult result)
        : base("Writing the archive failed.") => Result = result;

    /// <summary>What the write returned.</summary>
    public WriteResult Result { get; }
}
