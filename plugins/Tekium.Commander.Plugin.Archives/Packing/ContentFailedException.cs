using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.Packing;

namespace Tekium.Commander.Plugin.Archives.Packing;

/// <summary>
/// Reading a file being packed failed, or it was not the size it was added with: carried through the
/// <see cref="Stream"/> a zip entry is copied from, thrown by <see cref="ContentStream"/> and turned back into its
/// result by the archive writers (invariant 3). Never leaves the plugin.
/// </summary>
[SuppressMessage(
    "Design",
    "CA1064:Exceptions should be public",
    Justification = "Thrown and caught inside this plugin only, to cross a Stream API; never seen by the host.")]
internal sealed class ContentFailedException : Exception
{
    public ContentFailedException()
    {
    }

    public ContentFailedException(string message)
        : base(message)
    {
    }

    public ContentFailedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public ContentFailedException(PackResult result)
        : base("Reading the file being packed failed.") => Result = result;

    /// <summary><see cref="ContentNotRead"/> or <see cref="ContentChanged"/>.</summary>
    public PackResult Result { get; }
}
