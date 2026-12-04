using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Plugin.Archives.Blocking;

namespace Tekium.Commander.Plugin.Archives.Compressed;

/// <summary>
/// bzip2 or xz, with the compression library's decoder, which reads synchronously: it runs on a thread of its own
/// (docs/adr/0043 §2). Both formats check their own CRCs and throw when one does not match.
/// </summary>
/// <param name="open">Makes the decoder over the compressed stream it is given.</param>
internal sealed class BlockingDecoder(Func<Stream, Stream> open) : IDecoder
{
    private readonly BlockingWorker _worker = new();
    private readonly BlockingSource _source = new();
    private Stream? _decoder;

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "The boundary with the compression library, which says damaged with any exception type (docs/adr/0043 §3).")]
    public async ValueTask<ReadResult> ReadAsync(IRandomAccessReadHandle archive, VfsPath path, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        try
        {
            int read = await _worker.RunAsync(() =>
            {
                _source.Handle = archive;
                _source.Token = cancellationToken;
                try
                {
                    _decoder ??= open(_source);
                    return _decoder.Read(buffer.Span);
                }
                finally
                {
                    _source.Handle = null;
                    _source.Token = default;
                }
            }).ConfigureAwait(false);
            return new BytesRead(read);
        }
        catch (Exception exception)
        {
            return LibraryFailure.Of(exception, path, cancellationToken);
        }
    }

    public async ValueTask DisposeAsync()
    {
        Stream? decoder = _decoder;
        _decoder = null;
        if (decoder is not null)
        {
            await _worker.RunAsync(() =>
            {
                decoder.Dispose();
                return 0;
            }).ConfigureAwait(false);
        }

        await _worker.DisposeAsync().ConfigureAwait(false);
        await _source.DisposeAsync().ConfigureAwait(false);
    }
}
