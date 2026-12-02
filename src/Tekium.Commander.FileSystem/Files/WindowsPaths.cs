namespace Tekium.Commander.FileSystem.Files;

/// <summary>Extended-length form (<c>\\?\</c>) so paths past 260 characters work without an app manifest.</summary>
internal static class WindowsPaths
{
    public static string Extended(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            return path;
        }

        // \\?\ turns off normalization: the path must already use backslashes and be absolute.
        string full = Path.GetFullPath(path.Replace('/', '\\'));
        return full.StartsWith(@"\\", StringComparison.Ordinal) ? string.Concat(@"\\?\UNC\", full.AsSpan(2)) : string.Concat(@"\\?\", full);
    }
}
