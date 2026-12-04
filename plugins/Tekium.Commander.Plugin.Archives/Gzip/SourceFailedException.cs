using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Plugin.Archives.Gzip;

/// <summary>
/// A read of the compressed archive that did not return bytes, carried through <see cref="System.IO.Compression.GZipStream"/>,
/// whose API is a <see cref="Stream"/>: thrown by <see cref="SourceStream"/> and caught by <see cref="Inflater"/>, which
/// turns it back into the result it carries (invariant 3). Never leaves the plugin.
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
