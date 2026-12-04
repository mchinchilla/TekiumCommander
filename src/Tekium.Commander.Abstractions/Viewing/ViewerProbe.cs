namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>What a viewer decides on: the file's name and its first bytes, read once for every viewer.</summary>
/// <param name="FileName">The name, without its folder.</param>
/// <param name="Length">The file's length in bytes.</param>
/// <param name="Head">
/// The first <see cref="HeadLength"/> bytes, or the whole file when it is shorter. Valid only during
/// <see cref="IFileViewer.Match"/> and <see cref="IFileViewer.OpenAsync"/>.
/// </param>
public readonly record struct ViewerProbe(string FileName, long Length, ReadOnlyMemory<byte> Head)
{
    /// <summary>How many bytes the host reads for <see cref="Head"/>.</summary>
    public const int HeadLength = 8192;

    /// <summary>Whether <see cref="Head"/> is the whole file.</summary>
    public bool IsWholeFile => Head.Length >= Length;
}
