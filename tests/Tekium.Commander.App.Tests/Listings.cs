using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.App.Tests;

internal static class Listings
{
    /// <summary>A local folder in the host's own path form: on Windows the app joins names with '\\'.</summary>
    public static readonly VfsPath Here = VfsPath.Local(OperatingSystem.IsWindows() ? @"C:\here" : "/here");

    /// <summary>A path under <see cref="Here"/>, joined as the app joins it.</summary>
    public static string Under(params string[] names)
    {
        string path = Here.Path;
        foreach (string name in names)
        {
            path = Path.Join(path, name);
        }

        return path;
    }

    public static DirectoryListing Of(int count)
    {
        using var builder = new DirectoryListingBuilder();
        for (int i = 0; i < count; i++)
        {
            builder.Add($"file-{i:D6}.txt".AsSpan(), FileEntryKind.File, FileEntryAttributes.None, i, DateTime.UnixEpoch.Ticks);
        }

        return builder.Build(Here);
    }

    /// <summary>The names-only first look at <see cref="Of"/>: same names, metadata pending.</summary>
    public static DirectoryListing Names(int count)
    {
        using var builder = new DirectoryListingBuilder();
        for (int i = 0; i < count; i++)
        {
            builder.Add($"file-{i:D6}.txt".AsSpan(), FileEntryKind.File, FileEntryAttributes.MetadataPending, 0, 0);
        }

        return builder.Build(Here);
    }

    /// <summary>Folders first in the given order, then files; every entry has size = its position.</summary>
    public static DirectoryListing With(VfsPath path, params string[] names)
    {
        using var builder = new DirectoryListingBuilder();
        for (int i = 0; i < names.Length; i++)
        {
            string name = names[i];
            bool folder = name.EndsWith('/', StringComparison.Ordinal) && name.Length > 1;
            FileEntryAttributes attributes = name.StartsWith('.', StringComparison.Ordinal) ? FileEntryAttributes.Hidden : FileEntryAttributes.None;
            builder.Add(
                folder ? name.AsSpan(0, name.Length - 1) : name.AsSpan(),
                folder ? FileEntryKind.Directory : FileEntryKind.File,
                attributes,
                i,
                DateTime.UnixEpoch.Ticks);
        }

        return builder.Build(path);
    }

    public static bool IsDisposed(DirectoryListing listing)
    {
        if (listing.Count == 0)
        {
            throw new ArgumentException("Needs at least one entry to probe.", nameof(listing));
        }

        try
        {
            _ = listing.GetNameUtf8(0);
            return false;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }
}
