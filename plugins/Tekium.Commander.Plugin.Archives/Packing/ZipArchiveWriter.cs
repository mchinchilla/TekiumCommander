using System.IO.Compression;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Packing;

namespace Tekium.Commander.Plugin.Archives.Packing;

/// <summary>
/// A zip being written with <see cref="ZipArchive"/>. Entries are written as they come: on a stream that cannot seek,
/// sizes follow each entry's data (a data descriptor), so nothing is buffered. Unix permission bits go in the upper half
/// of the external attributes, as Info-ZIP keeps them.
/// </summary>
internal sealed class ZipArchiveWriter(IWriteHandle output) : IArchiveWriter
{
    private const int FileType = 0x8000;      // S_IFREG
    private const int DirectoryType = 0x4000; // S_IFDIR
    private const int MsDosDirectory = 0x10;

    private readonly OutputStream _output = new(output);
    private ZipArchive? _zip;
    private bool _finished;

    public async ValueTask<PackResult> AddDirectoryAsync(PackEntry entry, CancellationToken cancellationToken)
    {
        try
        {
            ZipArchive zip = await OpenAsync(cancellationToken).ConfigureAwait(false);
            ZipArchiveEntry folder = zip.CreateEntry(entry.Name + "/", CompressionLevel.NoCompression);
            Describe(folder, entry, DirectoryType, 0x1ED /* 0755 */);
            folder.ExternalAttributes |= MsDosDirectory;

            // Opened and closed here, so its header is written now and asynchronously: left unopened, the next entry
            // would make the archive finish it with a synchronous write.
            Stream nothing = await folder.OpenAsync(cancellationToken).ConfigureAwait(false);
            await nothing.DisposeAsync().ConfigureAwait(false);
            return new Packed();
        }
        catch (OutputFailedException failure)
        {
            return Abandon(failure.Result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _output.Abandon();
            return new Cancelled();
        }
    }

    public async ValueTask<PackResult> AddFileAsync(PackEntry entry, IReadHandle content, CancellationToken cancellationToken)
    {
        try
        {
            ZipArchive zip = await OpenAsync(cancellationToken).ConfigureAwait(false);
            ZipArchiveEntry file = zip.CreateEntry(entry.Name, CompressionLevel.Optimal);
            Describe(file, entry, FileType, 0x1A4 /* 0644 */);
            Stream data = await file.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using (data.ConfigureAwait(false))
            {
                var source = new ContentStream(content, entry.Size);
                await using (source.ConfigureAwait(false))
                {
                    await source.CopyToAsync(data, cancellationToken).ConfigureAwait(false);
                }
            }

            return new Packed();
        }
        catch (OutputFailedException failure)
        {
            return Abandon(failure.Result);
        }
        catch (ContentFailedException failure)
        {
            _output.Abandon();
            return failure.Result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _output.Abandon();
            return new Cancelled();
        }
    }

    public async ValueTask<PackResult> FinishAsync(CancellationToken cancellationToken)
    {
        try
        {
            ZipArchive zip = await OpenAsync(cancellationToken).ConfigureAwait(false);
            _finished = true;
            await zip.DisposeAsync().ConfigureAwait(false);   // writes the central directory
            return new Packed();
        }
        catch (OutputFailedException failure)
        {
            return Abandon(failure.Result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _output.Abandon();
            return new Cancelled();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_zip is { } zip && !_finished)
        {
            // Unfinished: whatever it still writes goes nowhere; the archive is being deleted.
            _output.Abandon();
            await zip.DisposeAsync().ConfigureAwait(false);
        }

        await _output.DisposeAsync().ConfigureAwait(false);
    }

    private static void Describe(ZipArchiveEntry zipEntry, PackEntry entry, int type, int defaultMode)
    {
        if (entry.LastWriteUtcTicks > 0)
        {
            // A zip keeps local time from 1980 to 2107, checked on the local year: outside it the writer would throw.
            DateTimeOffset local = new DateTimeOffset(entry.LastWriteUtcTicks, TimeSpan.Zero).ToLocalTime();
            if (local.Year is >= 1980 and < 2108)
            {
                zipEntry.LastWriteTime = local;
            }
        }

        zipEntry.ExternalAttributes = (type | ((entry.UnixMode ?? defaultMode) & 0xFFF)) << 16;
    }

    private async ValueTask<ZipArchive> OpenAsync(CancellationToken cancellationToken) =>
        _zip ??= await ZipArchive.CreateAsync(_output, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, cancellationToken).ConfigureAwait(false);

    private PackResult Abandon(WriteResult result)
    {
        _output.Abandon();
        return new OutputNotWritten(result);
    }
}
