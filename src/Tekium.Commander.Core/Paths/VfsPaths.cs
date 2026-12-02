using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Core.Paths;

/// <summary>
/// Parent/child arithmetic on <see cref="VfsPath"/>. The <c>file</c> scheme follows the host OS rules (drive roots and
/// UNC shares on Windows); every other scheme uses '/'-separated absolute paths rooted at "/" (docs/adr/0008).
/// Pure string work, no I/O.
/// </summary>
internal static class VfsPaths
{
    public static bool TryGetParent(VfsPath path, out VfsPath parent, out string? childName)
    {
        if (IsLocal(path))
        {
            string trimmed = Path.TrimEndingDirectorySeparator(path.Path);
            string? up = Path.GetDirectoryName(trimmed);
            if (up is null)
            {
                parent = default;
                childName = null;
                return false;
            }

            parent = path with { Path = up };
            childName = Path.GetFileName(trimmed);
            return true;
        }

        ReadOnlySpan<char> text = path.Path.AsSpan();
        while (text.Length > 1 && text[^1] == '/')
        {
            text = text[..^1];
        }

        int slash = text.LastIndexOf('/');
        if (text.Length <= 1 || slash < 0)
        {
            parent = default;
            childName = null;
            return false;
        }

        parent = path with { Path = slash == 0 ? "/" : text[..slash].ToString() };
        childName = text[(slash + 1)..].ToString();
        return true;
    }

    public static VfsPath Child(VfsPath directory, string name)
    {
        if (IsLocal(directory))
        {
            return directory with { Path = Path.Join(directory.Path, name) };
        }

        string parent = directory.Path;
        return directory with { Path = parent.Length > 0 && parent[^1] == '/' ? string.Concat(parent, name) : string.Concat(parent, "/", name) };
    }

    private static bool IsLocal(VfsPath path) => string.Equals(path.Scheme, VfsPath.LocalScheme, StringComparison.OrdinalIgnoreCase);
}
