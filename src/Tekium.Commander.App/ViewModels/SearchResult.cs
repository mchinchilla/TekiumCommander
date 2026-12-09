using Tekium.Commander.Abstractions;

namespace Tekium.Commander.App.ViewModels;

/// <summary>One file or folder a search found (docs/adr/0059), with the address shown for it.</summary>
internal sealed class SearchResult(VfsPath path, bool isDirectory, string text)
{
    public VfsPath Path { get; } = path;

    public bool IsDirectory { get; } = isDirectory;

    public string Text { get; } = text;
}
