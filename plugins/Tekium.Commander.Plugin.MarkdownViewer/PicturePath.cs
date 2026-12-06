using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Plugin.MarkdownViewer;

/// <summary>
/// Where a picture a document names (<c>![](img/logo.png)</c>) is: beside the document, through the same provider, so
/// it is found on disk, inside an archive or on a server alike. Only relative paths: a web address is never fetched.
/// </summary>
internal static class PicturePath
{
    /// <returns>The picture's path; null for a web address, a scheme, an absolute path, or one above the root.</returns>
    public static VfsPath? Resolve(VfsPath document, string url)
    {
        // ':' rules out every scheme (https:, data:, mailto:) and a drive (C:\); '/' a path from a site's root.
        if (url.Length == 0 || url[0] is '#' or '/' or '\\' || url.Contains(':', StringComparison.Ordinal))
        {
            return null;
        }

        int end = url.AsSpan().IndexOfAny('?', '#');
        string relative = Uri.UnescapeDataString(end < 0 ? url : url[..end]);
        string current = document.Path;
        int cut = current.AsSpan().LastIndexOfAny('/', '\\');
        if (cut < 0 || relative.Length == 0)
        {
            return null;
        }

        char separator = current[cut];
        var segments = new List<string>(current[..cut].Split(separator));
        foreach (string part in relative.Split('/', '\\'))
        {
            if (part is "" or ".")
            {
                continue;
            }

            if (part == "..")
            {
                if (segments.Count <= 1)
                {
                    return null;   // above the root
                }

                segments.RemoveAt(segments.Count - 1);
                continue;
            }

            segments.Add(part);
        }

        return document with { Path = string.Join(separator, segments) };
    }
}
