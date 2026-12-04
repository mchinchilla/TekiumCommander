using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Xunit;

namespace Tekium.Commander.Plugin.Archives.Tests;

/// <summary>The archives in Fixtures, and reading them through a provider.</summary>
internal static class FixtureArchives
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static string PathOf(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    public static VfsPath At(IFileSystemProvider reader, string archive, string inner) =>
        new(reader.Scheme, inner) { Container = new VfsContainer(VfsPath.Local(archive)) };

    /// <summary>"name:Kind:size" for each entry of a folder, sorted.</summary>
    public static async Task<string[]> ListAsync(IFileSystemProvider reader, string archive, string inner)
    {
        ListResult result = await reader.ListAsync(At(reader, archive, inner), Token);
        using DirectoryListing listing = Assert.IsType<Listed>(result.Value).Listing;
        return [.. Enumerable.Range(0, listing.Count).Select(i => $"{listing.GetName(i)}:{listing[i].Kind}:{listing[i].Size}").Order(StringComparer.Ordinal)];
    }

    /// <summary>The whole content, or the result that stopped it: from opening, or from reading.</summary>
    public static async Task<(byte[]? Content, object? Failure)> TryReadAsync(IFileSystemProvider reader, string archive, string inner, int stopAfter = int.MaxValue)
    {
        OpenReadResult opened = await reader.OpenReadAsync(At(reader, archive, inner), Token);
        if (opened.Value is not Opened { Handle: var handle })
        {
            return (null, opened.Value);
        }

        await using (handle)
        {
            using var content = new MemoryStream();
            byte[] buffer = new byte[7_000];
            while (content.Length < stopAfter)
            {
                ReadResult read = await handle.ReadAsync(buffer, Token);
                if (read.Value is not BytesRead bytes)
                {
                    return (null, read.Value);
                }

                if (bytes.Count == 0)
                {
                    break;
                }

                await content.WriteAsync(buffer.AsMemory(0, bytes.Count), Token);
            }

            return (content.ToArray(), null);
        }
    }

    public static async Task<byte[]> ReadAsync(IFileSystemProvider reader, string archive, string inner)
    {
        (byte[]? content, object? failure) = await TryReadAsync(reader, archive, inner);
        Assert.True(content is not null, $"{inner}: {failure}");
        return content;
    }

    public static uint Crc(byte[] content)
    {
        var crc = new Zip.Crc32();
        crc.AppendPortable(content);
        return crc.Value;
    }
}
