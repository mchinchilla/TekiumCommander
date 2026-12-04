using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.TextViewer;

/// <summary>
/// A text file as lines, read on demand through its provider (docs/adr/0035 §5): a sparse index keeps where every
/// <see cref="Stride"/>th line starts, so a file of millions of lines costs a few MB, and reading a line seeks to its
/// checkpoint and walks at most <see cref="Stride"/> − 1 lines. Never reads the file whole.
/// </summary>
internal sealed class TextDocument : ITextDocument
{
    /// <summary>One checkpoint every this many lines.</summary>
    internal const int Stride = 64;

    /// <summary>Bytes read at a time; a multiple of every code unit, so a unit never straddles two chunks.</summary>
    internal const int ChunkSize = 64 * 1024;

    [SuppressMessage(
        "Reliability",
        "CA2213:Disposable fields should be disposed",
        Justification = "Never disposed on purpose: a call still waiting when the document is disposed must get ObjectDisposedException from the document, not from the gate. Without AvailableWaitHandle it holds no OS handle.")]
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ChunkReader _reader;
    private readonly VfsPath _path;
    private readonly TextFormat _format;
    private readonly LineScan _scan;
    private readonly Encoding _encoding;
    private byte[] _chunk = ArrayPool<byte>.Shared.Rent(ChunkSize);
    private long[] _checkpoints = new long[16];
    private int _checkpointCount;

    /// <summary>Lines whose break was found.</summary>
    private int _breaks;

    /// <summary>Where the line after the last break found starts.</summary>
    private long _nextLineStart;

    /// <summary>Bytes scanned for breaks so far, from the start of the file.</summary>
    private long _scanned;

    private bool _complete;
    private bool _disposed;

    /// <param name="reader">The file, owned from now on.</param>
    /// <param name="path">For outcomes.</param>
    /// <param name="format">Its encoding.</param>
    /// <param name="length">Its length in bytes.</param>
    public TextDocument(ChunkReader reader, VfsPath path, TextFormat format, long length)
    {
        _reader = reader;
        _path = path;
        _format = format;
        _scan = new LineScan(format);
        _encoding = format.CreateEncoding();
        Length = length;
        _nextLineStart = format.BomLength;
        _scanned = format.BomLength;
        _checkpoints[0] = format.BomLength;
        _checkpointCount = 1;
        _complete = length <= format.BomLength;
    }

    public string EncodingName => _format.Name;

    public long Length { get; }

    /// <summary>Lines known now: the last one counts once the end of the file confirms it is not empty.</summary>
    private int KnownLines => _breaks + (_complete && _nextLineStart < Length ? 1 : 0);

    /// <summary>
    /// Scans one chunk at a time and lets readers in between, so scrolling stays responsive while a large file indexes
    /// in the background.
    /// </summary>
    public async ValueTask<TextIndexResult> IndexAsync(int lines, CancellationToken cancellationToken)
    {
        while (true)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return new Cancelled();
            }

            await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            try
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_complete || _breaks >= lines)
                {
                    return new TextIndexed(KnownLines, _complete);
                }

                TextIndexResult step = await ScanChunkAsync(cancellationToken).ConfigureAwait(false);
                if (step.Value is not TextIndexed)
                {
                    return step;
                }
            }
            finally
            {
                _gate.Release();
            }
        }
    }

    public async ValueTask<TextReadResult> ReadLinesAsync(int first, int count, int maxChars, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(first);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxChars, 1);

        // The checkpoint before the first line must be known: index up to it.
        TextIndexResult indexed = await IndexAsync(first / Stride * Stride, cancellationToken).ConfigureAwait(false);
        switch (indexed)
        {
            case TextIndexed:
                break;
            case Unreadable unreadable:
                return unreadable;
            case Unavailable unavailable:
                return unavailable;
            case Failed failed:
                return failed;
            case Cancelled cancelled:
                return cancelled;
        }

        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            int checkpoint = first / Stride;
            if (count == 0 || checkpoint >= _checkpointCount)
            {
                return new LinesRead([]);   // past the end
            }

            return await ReadFromAsync(_checkpoints[checkpoint], first - (checkpoint * Stride), count, maxChars, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            ArrayPool<byte>.Shared.Return(_chunk);
            _chunk = [];
            await _reader.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Finds the breaks in the next chunk. Under the gate.</summary>
    private async ValueTask<TextIndexResult> ScanChunkAsync(CancellationToken cancellationToken)
    {
        long start = _scanned;
        ReadResult read = await _reader.ReadAtAsync(start, _chunk.AsMemory(0, ChunkSize), ReadCursor.Index, cancellationToken).ConfigureAwait(false);
        (int got, TextIndexResult notRead) = read switch
        {
            BytesRead bytesRead => (bytesRead.Count, default(TextIndexResult)),
            Unreadable unreadable => (-1, unreadable),
            Unavailable unavailable => (-1, unavailable),
            Failed failed => (-1, failed),
            Cancelled cancelled => (-1, cancelled),
        };
        if (got < 0)
        {
            return notRead;
        }

        ReadOnlySpan<byte> bytes = _chunk.AsSpan(0, got);
        int from = 0;
        while (true)
        {
            int found = _scan.IndexOfBreak(bytes[from..], start + from);
            if (found < 0)
            {
                break;
            }

            from += found + _scan.BreakLength;
            _breaks++;
            _nextLineStart = start + from;
            if (_breaks % Stride == 0)
            {
                AddCheckpoint(_nextLineStart);
            }
        }

        _scanned = start + got;
        if (got < ChunkSize || _scanned >= Length)
        {
            _complete = true;
        }

        return new TextIndexed(KnownLines, _complete);
    }

    private void AddCheckpoint(long offset)
    {
        if (_checkpointCount == _checkpoints.Length)
        {
            Array.Resize(ref _checkpoints, _checkpoints.Length * 2);
        }

        _checkpoints[_checkpointCount++] = offset;
    }

    /// <summary>
    /// From a checkpoint at <paramref name="offset"/>, skips <paramref name="skip"/> lines and decodes up to
    /// <paramref name="count"/>, each cut to <paramref name="maxChars"/>. Under the gate.
    /// </summary>
    private async ValueTask<TextReadResult> ReadFromAsync(long offset, int skip, int count, int maxChars, CancellationToken cancellationToken)
    {
        var lines = new List<string>(count);
        int maxBytes = maxChars * _format.MaxBytesPerChar;
        byte[] line = ArrayPool<byte>.Shared.Rent(Math.Min(maxBytes, 4096));
        int lineLength = 0;
        try
        {
            long position = offset;
            while (lines.Count < count)
            {
                ReadResult read = await _reader.ReadAtAsync(position, _chunk.AsMemory(0, ChunkSize), ReadCursor.Lines, cancellationToken).ConfigureAwait(false);
                (int got, TextReadResult notRead) = read switch
                {
                    BytesRead bytesRead => (bytesRead.Count, default(TextReadResult)),
                    Unreadable unreadable => (-1, unreadable),
                    Unavailable unavailable => (-1, unavailable),
                    Failed failed => (-1, failed),
                    Cancelled cancelled => (-1, cancelled),
                };
                if (got < 0)
                {
                    return notRead;
                }

                if (got == 0)
                {
                    // The last line has no break after it.
                    if (skip == 0 && lineLength > 0)
                    {
                        lines.Add(Decode(line.AsSpan(0, lineLength), maxChars));
                    }

                    break;
                }

                ReadOnlySpan<byte> bytes = _chunk.AsSpan(0, got);
                int from = 0;
                while (from < got && lines.Count < count)
                {
                    int found = _scan.IndexOfBreak(bytes[from..], position + from);
                    int end = found < 0 ? got : from + found;
                    if (skip == 0)
                    {
                        // Keep only what can show: a long line is cut before it is decoded.
                        int take = Math.Min(end - from, maxBytes - lineLength);
                        if (take > 0)
                        {
                            if (lineLength + take > line.Length)
                            {
                                byte[] bigger = ArrayPool<byte>.Shared.Rent(Math.Min(maxBytes, Math.Max(line.Length * 2, lineLength + take)));
                                line.AsSpan(0, lineLength).CopyTo(bigger);
                                ArrayPool<byte>.Shared.Return(line);
                                line = bigger;
                            }

                            bytes.Slice(from, take).CopyTo(line.AsSpan(lineLength));
                            lineLength += take;
                        }
                    }

                    if (found < 0)
                    {
                        break;
                    }

                    if (skip > 0)
                    {
                        skip--;
                    }
                    else
                    {
                        lines.Add(Decode(line.AsSpan(0, lineLength), maxChars));
                        lineLength = 0;
                    }

                    from = end + _scan.BreakLength;
                }

                position += got;
                if (got < ChunkSize)
                {
                    if (lines.Count < count && skip == 0 && lineLength > 0)
                    {
                        lines.Add(Decode(line.AsSpan(0, lineLength), maxChars));
                    }

                    break;
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(line);
        }

        return new LinesRead(lines);
    }

    /// <summary>The line as text, without the carriage return of a CRLF break, cut to <paramref name="maxChars"/>.</summary>
    private string Decode(ReadOnlySpan<byte> bytes, int maxChars)
    {
        string text = _encoding.GetString(bytes);
        int length = Math.Min(text.Length, maxChars);
        if (length < text.Length && length > 0 && char.IsHighSurrogate(text[length - 1]))
        {
            length--;   // never half a surrogate pair
        }

        if (length == text.Length && length > 0 && text[^1] == '\r')
        {
            length--;
        }

        return length == text.Length ? text : text[..length];
    }
}
