using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.App.Tests;

internal static class Listings
{
    public static readonly VfsPath Here = VfsPath.Local("/here");

    public static DirectoryListing Of(int count)
    {
        using var builder = new DirectoryListingBuilder();
        for (int i = 0; i < count; i++)
        {
            builder.Add($"file-{i:D6}.txt".AsSpan(), FileEntryKind.File, FileEntryAttributes.None, i, DateTime.UnixEpoch.Ticks);
        }

        return builder.Build(Here);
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
