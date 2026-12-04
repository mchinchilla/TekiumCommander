using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Plugin.Archives.Tests;

/// <summary>An archive being written into memory; fails every write from <see cref="FailAfter"/> bytes on.</summary>
internal sealed class MemoryOutput : IWriteHandle
{
    private readonly MemoryStream _bytes = new();

    /// <summary>Bytes accepted before writes fail with no space; unlimited by default.</summary>
    public long FailAfter { get; init; } = long.MaxValue;

    /// <summary>Writes that came after a failed one: an abandoned archive must not keep writing.</summary>
    public int WritesAfterFailure { get; private set; }

    public byte[] Bytes => _bytes.ToArray();

    private bool _failed;

    public ValueTask<WriteResult> WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
    {
        if (_failed)
        {
            WritesAfterFailure++;
        }

        if (_bytes.Length + buffer.Length > FailAfter)
        {
            _failed = true;
            return ValueTask.FromResult<WriteResult>(new NoSpace(new VfsPath("mem", "/out")));
        }

        _bytes.Write(buffer.Span);
        return ValueTask.FromResult<WriteResult>(new Written());
    }

    public ValueTask<CommitResult> CommitAsync(EntrySnapshot source, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Packers never commit: the caller does.");

    public ValueTask DisposeAsync()
    {
        _bytes.Dispose();
        return ValueTask.CompletedTask;
    }
}
