using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Connections;

namespace Tekium.Commander.Core.Paths;

/// <summary>
/// Parent/child arithmetic on <see cref="VfsPath"/>. The <c>file</c> scheme follows the host OS rules (drive roots and
/// UNC shares on Windows); every other scheme uses '/'-separated absolute paths rooted at "/" (docs/adr/0008). Inside an
/// archive, the root's parent is the folder holding the archive (docs/adr/0016). Pure string work, no I/O.
/// </summary>
internal static class VfsPaths
{
    /// <summary>
    /// The server <paramref name="path"/> lives on: its own, or that of the archive holding it, outermost first
    /// (docs/adr/0055). Null on the local disk and in archives there.
    /// </summary>
    public static RemoteServer? ServerOf(VfsPath path)
    {
        VfsPath outermost = path;
        while (outermost.Container is { } container)
        {
            outermost = container.File;
        }

        return outermost.Authority is { } authority ? new RemoteServer(outermost.Scheme, authority) : null;
    }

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

        if (!string.Equals(path.Scheme, ancestor.Scheme, StringComparison.OrdinalIgnoreCase) || path.Authority != ancestor.Authority)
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

    /// <summary>
    /// Where <paramref name="path"/> is once <paramref name="from"/> is renamed to <paramref name="to"/> (docs/adr/0053):
    /// the same place under the new name, inside an archive whose file moved too. Null when it is not inside
    /// <paramref name="from"/>. Compared as <see cref="IsSameOrUnder"/> compares, ignoring case.
    /// </summary>
    public static VfsPath? Rebase(VfsPath path, VfsPath from, VfsPath to)
    {
        if (path.Container != from.Container)
        {
            return path.Container is { } container && Rebase(container.File, from, to) is { } file
                ? path with { Container = new VfsContainer(file) }
                : null;
        }

        if (!IsSameOrUnder(path, from))
        {
            return null;
        }

        ReadOnlySpan<char> rest = Trim(path.Path)[Trim(from.Path).Length..];
        return rest.Length == 0 ? to : to with { Path = string.Concat(Trim(to.Path), rest) };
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
    /// Whether two paths are in one file system: the same scheme, server and account, and archive. Only then can a
    /// provider rename or copy between them by itself; one provider may serve many servers (docs/adr/0022).
    /// </summary>
    public static bool SameFileSystem(VfsPath a, VfsPath b) =>
        a.Container == b.Container && a.Authority == b.Authority && string.Equals(a.Scheme, b.Scheme, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// How a path is shown to the user. A local path as it is; any other file system as <c>scheme://authority/path</c>
    /// (<c>sftp://ana@host:22/home</c>, <c>mem:///a</c>); inside an archive, the archive's own path followed by the inner
    /// path (<c>/home/u/a.zip/docs</c>). Paths are data, never translated (invariant 11).
    /// </summary>
    public static string Display(VfsPath path) => Display(path, OperatingSystem.IsWindows());

    /// <summary>
    /// <see cref="Display(VfsPath)"/> under the given rules. With <paramref name="windows"/>, the inside of an archive on
    /// the local disk is shown with '\' like the disk path before it; an archive elsewhere keeps the '/' of its address.
    /// </summary>
    public static string Display(VfsPath path, bool windows)
    {
        if (path.Container is not { } container)
        {
            return IsLocal(path) ? path.Path : string.Concat(path.Scheme, "://", path.Authority?.ToString(), path.Path);
        }

        string archive = Display(container.File, windows);
        if (path.Path == "/")
        {
            return archive;
        }

        return BackslashesInside(path, windows) ? string.Concat(archive, path.Path.Replace('/', '\\')) : string.Concat(archive, path.Path);
    }

    /// <summary>Whether the inside of <paramref name="path"/>'s archives reads with '\': on Windows, under a local file.</summary>
    private static bool BackslashesInside(VfsPath path, bool windows)
    {
        if (!windows)
        {
            return false;
        }

        VfsPath outermost = path;
        while (outermost.Container is { } container)
        {
            outermost = container.File;
        }

        return IsLocal(outermost);
    }

    /// <summary>
    /// What typed text means seen from <paramref name="current"/>:
    /// <list type="bullet">
    /// <item>inside the innermost archive whose shown path it starts with;</item>
    /// <item><c>scheme://[user@]host[:port][/path]</c> anywhere, the missing user and port filled in from
    /// <paramref name="defaults"/>; <c>file://</c> followed by a local path is the local disk;</item>
    /// <item>otherwise a path in the file system holding the outermost archive, or the current one.</item>
    /// </list>
    /// A password in the address is refused, never kept (docs/adr/0022).
    /// </summary>
    public static TypedLocation FromTyped(VfsPath current, string typed, AddressDefaults defaults) =>
        FromTyped(current, typed, defaults, OperatingSystem.IsWindows());

    /// <summary>
    /// <see cref="FromTyped(VfsPath, string, AddressDefaults)"/> under the given rules. With <paramref name="windows"/>,
    /// inside an archive on the local disk either separator is accepted and the archive's own name ignores case, as
    /// Windows names do.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Globalization",
        "CA1308:Normalize strings to uppercase",
        Justification = "URI schemes are case-insensitive and canonically lowercase (RFC 3986 §3.1), like every registered provider scheme.")]
    public static TypedLocation FromTyped(VfsPath current, string typed, AddressDefaults defaults, bool windows)
    {
        ArgumentNullException.ThrowIfNull(typed);
        ArgumentNullException.ThrowIfNull(defaults);
        bool backslashes = BackslashesInside(current, windows);
        StringComparison names = backslashes ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        VfsPath at = current;
        while (at.Container is { } container)
        {
            string root = Display(container.File, windows);
            if (typed.StartsWith(root, names)
                && (typed.Length == root.Length || typed[root.Length] == '/' || (backslashes && typed[root.Length] == '\\')))
            {
                string inner = typed.Length == root.Length ? "/" : typed[root.Length..];
                return new TypedPath(at with { Path = backslashes ? inner.Replace('\\', '/') : inner });
            }

            at = container.File;
        }

        int schemeEnd = SchemeEnd(typed);
        return schemeEnd < 0 ? new TypedPath(at with { Path = typed }) : Address(typed[..schemeEnd].ToLowerInvariant(), typed[(schemeEnd + 3)..], defaults);
    }

    /// <summary>Where <c>://</c> starts after a scheme name (a letter, then letters, digits, <c>+ - .</c>); -1 if it does not.</summary>
    private static int SchemeEnd(string typed)
    {
        int end = typed.IndexOf("://", StringComparison.Ordinal);
        if (end < 1 || !char.IsAsciiLetter(typed[0]))
        {
            return -1;
        }

        foreach (char c in typed.AsSpan(1, end - 1))
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('+' or '-' or '.'))
            {
                return -1;
            }
        }

        return end;
    }

    private static TypedLocation Address(string scheme, string rest, AddressDefaults defaults)
    {
        if (scheme == VfsPath.LocalScheme)
        {
            // file:///C:/x on Windows: the OS path starts at the drive.
            string local = OperatingSystem.IsWindows() && rest.Length > 2 && rest[0] == '/' && rest[2] == ':' ? rest[1..] : rest;
            return local.Length == 0 ? new AddressRejected(AddressProblem.Malformed) : new TypedPath(VfsPath.Local(local));
        }

        int close = rest.Length > 0 && rest[0] == '[' ? rest.IndexOf(']', StringComparison.Ordinal) : 0;
        if (close < 0)
        {
            return new AddressRejected(AddressProblem.Malformed);
        }

        int slash = rest.IndexOf('/', close, StringComparison.Ordinal);
        string authority = slash < 0 ? rest : rest[..slash];
        string path = slash < 0 ? "/" : rest[slash..];
        int at = authority.LastIndexOf('@', StringComparison.Ordinal);
        if (at >= 0 && authority.AsSpan(0, at).Contains(':'))
        {
            return new AddressRejected(AddressProblem.PasswordInAddress);
        }

        bool remote = defaults.Schemes.TryGetDefaultPort(scheme, out int port);
        if (authority.Length == 0)
        {
            return remote ? new AddressRejected(AddressProblem.Malformed) : new TypedPath(new VfsPath(scheme, path));
        }

        if (!remote)
        {
            return new AddressRejected(AddressProblem.UnknownScheme);
        }

        string user = at >= 0 ? authority[..at] : defaults.User;
        string hostAndPort = authority[(at + 1)..];
        string host;
        string? portText;
        if (hostAndPort.Length > 0 && hostAndPort[0] == '[')
        {
            int end = hostAndPort.IndexOf(']', StringComparison.Ordinal);
            if (end < 0 || (end + 1 < hostAndPort.Length && hostAndPort[end + 1] != ':'))
            {
                return new AddressRejected(AddressProblem.Malformed);
            }

            host = hostAndPort[1..end];
            portText = end + 1 < hostAndPort.Length ? hostAndPort[(end + 2)..] : null;
        }
        else
        {
            int colon = hostAndPort.IndexOf(':', StringComparison.Ordinal);
            host = colon < 0 ? hostAndPort : hostAndPort[..colon];
            portText = colon < 0 ? null : hostAndPort[(colon + 1)..];
        }

        if (portText is not null && !int.TryParse(portText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out port))
        {
            return new AddressRejected(AddressProblem.Malformed);
        }

        return VfsAuthority.TryCreate(user, host, port, out VfsAuthority? parsed)
            ? new TypedPath(new VfsPath(scheme, path) { Authority = parsed })
            : new AddressRejected(AddressProblem.Malformed);
    }
}
