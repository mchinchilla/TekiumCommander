using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Plugin.Archives.Compressed;

/// <summary>
/// A read of the archive that did not return bytes, carried through a decompressor or the compression library, whose
/// API is a <see cref="Stream"/>: thrown by <see cref="SourceStream"/> and <see cref="Blocking.BlockingSource"/>, and
/// turned back into the result it carries where the decompressor is called (invariant 3). Never leaves the plugin.
/// </summary>
[SuppressMessage(
    "Design",
    "CA1064:Exceptions should be public",
    Justification = "Thrown and caught inside this plugin only, to cross a Stream API; never seen by the host.")]
internal sealed class SourceFailedException : Exception
{
    public SourceFailedException()
    {
    }

    public SourceFailedException(string message)
        : base(message)
    {
    }

    public SourceFailedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public SourceFailedException(ReadResult result)
        : base("Reading the compressed archive failed.") => Result = result;

    /// <summary>What the read returned.</summary>
    public ReadResult Result { get; }
}
