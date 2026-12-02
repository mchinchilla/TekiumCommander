using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Core.Paths;

/// <summary>
/// Parent/child arithmetic on <see cref="VfsPath"/>. The <c>file</c> scheme follows the host OS rules (drive roots and
/// UNC shares on Windows); every other scheme uses '/'-separated absolute paths rooted at "/" (docs/adr/0008). Inside an
/// archive, the root's parent is the folder holding the archive (docs/adr/0016). Pure string work, no I/O.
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
            // An archive's root goes back to where the archive is, with the cursor on it.
            if (path.Container is { } container)
            {
                return TryGetParent(container.File, out parent, out childName);
            }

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

    /// <summary>
    /// Whether <paramref name="path"/> is <paramref name="ancestor"/> or inside it, by whole segments and ignoring case:
    /// on a case-insensitive volume "/a/B" is inside "/a/b", and refusing a rare false match is safer than copying a
    /// folder into itself.
    /// </summary>
    public static bool IsSameOrUnder(VfsPath path, VfsPath ancestor)
    {
        if (path.Container != ancestor.Container)
        {
            // Content of an archive is under every folder above the archive file.
            return path.Container is { } container && IsSameOrUnder(container.File, ancestor);
        }

        if (!string.Equals(path.Scheme, ancestor.Scheme, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        ReadOnlySpan<char> inner = Trim(path.Path);
        ReadOnlySpan<char> outer = Trim(ancestor.Path);
        if (outer.Length == 0)
        {
            return true;   // the root contains everything
        }

        if (!inner.StartsWith(outer, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return inner.Length == outer.Length || IsSeparator(inner[outer.Length]);
    }

    private static ReadOnlySpan<char> Trim(string path)
    {
        ReadOnlySpan<char> text = path.AsSpan();
        while (text.Length > 0 && IsSeparator(text[^1]))
        {
            text = text[..^1];
        }

        return text;
    }

    private static bool IsSeparator(char c) => c == '/' || (OperatingSystem.IsWindows() && c == '\\');

    /// <summary>
    /// How a path is shown to the user: as it is, or inside an archive, the archive's own path followed by the inner
    /// path (<c>/home/u/a.zip/docs</c>). Paths are data, never translated (invariant 11).
    /// </summary>
    public static string Display(VfsPath path) =>
        path.Container is not { } container ? path.Path
        : path.Path == "/" ? Display(container.File)
        : string.Concat(Display(container.File), path.Path);

    /// <summary>
    /// What a typed path means seen from <paramref name="current"/>: inside the innermost archive whose shown path it
    /// starts with, otherwise in the file system holding the outermost archive (or the current one, outside archives).
    /// </summary>
    public static VfsPath FromTyped(VfsPath current, string typed)
    {
        VfsPath at = current;
        while (at.Container is { } container)
        {
            string root = Display(container.File);
            if (typed.StartsWith(root, StringComparison.Ordinal) && (typed.Length == root.Length || typed[root.Length] == '/'))
            {
                return at with { Path = typed.Length == root.Length ? "/" : typed[root.Length..] };
            }

            at = container.File;
        }

        return at with { Path = typed };
    }
}
