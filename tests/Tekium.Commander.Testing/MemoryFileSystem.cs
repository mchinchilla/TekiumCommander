using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Testing;

/// <summary>
/// A writable provider in memory that honors the contract the way a disk does (create-new, rename without replace,
/// one entry per delete, partial files on failure) and injects faults on demand. Paths are '/'-separated under
/// <see cref="Scheme"/>; the first segment of a path is its volume (renames across volumes are
/// <see cref="CrossDevice"/>). Links are opaque entries: never followed. The trash lives under "/.trash". Thread-safe.
/// </summary>
internal sealed class MemoryFileSystem : ITrashFileSystemProvider
{
    private readonly Dictionary<string, Node> _nodes;
    private readonly Lock _gate = new();
    private readonly List<(MemoryOp Op, string Path, MemoryFault Fault, long AfterBytes)> _faults = [];
    private long _used;

    public MemoryFileSystem(string scheme = "mem", bool caseSensitive = true, long capacity = long.MaxValue)
    {
        Scheme = scheme;
        Capacity = capacity;
        _nodes = new Dictionary<string, Node>(caseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase)
        {
            ["/"] = new Node(FileEntryKind.Directory),
        };
    }

    public string Scheme { get; }

    public FileSystemCapabilities Capabilities => FileSystemCapabilities.None;

    /// <summary>What a test declares; every call takes the one lock, so any number is safe.</summary>
    public int MaxConcurrentTransfers { get; init; } = 1;

    public bool GainsFromConcurrentTransfers { get; init; }

    /// <summary>
    /// The most one read returns, whatever the buffer, as a remote or archive reader does: a reader must not take a
    /// short read for the end of the file. Unlimited by default.
    /// </summary>
    public int ReadChunk { get; set; } = int.MaxValue;

    /// <summary>Bytes the volume holds; a write past it is <see cref="NoSpace"/>.</summary>
    public long Capacity { get; set; }

    /// <summary>Every call, in order, as "op path" — to assert what the engine did, not only what it left.</summary>
    public List<string> Calls { get; } = [];

    /// <summary>Runs before each call is carried out, with its "op path" text: to change the tree mid-operation.</summary>
    public Action<string>? BeforeCall { get; set; }

    public VfsPath Path(string path) => new(Scheme, path);

    // ---- arrange and inspect ----

    public void AddDirectory(string path)
    {
        lock (_gate)
        {
            _nodes[path] = new Node(FileEntryKind.Directory);
        }
    }

    public void AddFile(string path, string content, long lastWriteUtcTicks = 0, int? mode = 0b110_100_100)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(content);
        lock (_gate)
        {
            _nodes[path] = new Node(FileEntryKind.File) { Content = [.. bytes], LastWrite = lastWriteUtcTicks, Mode = mode };
            _used += bytes.Length;
        }
    }

    /// <summary>A file with exactly these bytes.</summary>
    public void AddFile(string path, byte[] content, long lastWriteUtcTicks = 0)
    {
        ArgumentNullException.ThrowIfNull(content);
        lock (_gate)
        {
            _nodes[path] = new Node(FileEntryKind.File) { Content = [.. content], LastWrite = lastWriteUtcTicks, Mode = 0b110_100_100 };
            _used += content.Length;
        }
    }

    /// <summary>A link. With a target, <see cref="ResolveAsync"/> follows it; listing and stat never do.</summary>
    public void AddLink(string path, bool toDirectory, string? target = null)
    {
        lock (_gate)
        {
            _nodes[path] = new Node(FileEntryKind.SymbolicLink) { LinkToDirectory = toDirectory, Target = target };
        }
    }

    /// <summary>Volumes (first path segment, e.g. "/d") whose entries cannot be trashed.</summary>
    public HashSet<string> VolumesWithoutTrash { get; } = [];

    /// <summary>Entries in the trash.</summary>
    public int TrashCount
    {
        get
        {
            lock (_gate)
            {
                return Children("/.trash").Count;
            }
        }
    }

    public bool Exists(string path)
    {
        lock (_gate)
        {
            return _nodes.ContainsKey(path);
        }
    }

    public string Content(string path)
    {
        lock (_gate)
        {
            return System.Text.Encoding.UTF8.GetString([.. _nodes[path].Content]);
        }
    }

    public EntrySnapshot Snapshot(string path)
    {
        lock (_gate)
        {
            return Snap(path, _nodes[path]);
        }
    }

    /// <summary>Every path below the root, sorted ordinally, directories marked with a trailing '/'.</summary>
    public string[] Tree()
    {
        lock (_gate)
        {
            List<string> all = [];
            foreach ((string path, Node node) in _nodes)
            {
                if (path != "/" && !path.StartsWith("/.trash", StringComparison.Ordinal))
                {
                    all.Add(node.Kind == FileEntryKind.Directory ? path + "/" : path);
                }
            }

            all.Sort(StringComparer.Ordinal);
            return [.. all];
        }
    }

    /// <summary>Makes <paramref name="op"/> on <paramref name="path"/> fail; for writes, after that many bytes of the file.</summary>
    public void FailOn(MemoryOp op, string path, MemoryFault fault, long afterBytes = 0)
    {
        lock (_gate)
        {
            _faults.Add((op, path, fault, afterBytes));
        }
    }

    // ---- IFileSystemProvider ----

    public ValueTask<ListResult> ListAsync(VfsPath path, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Record($"list {path.Path}");
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult<ListResult>(new Cancelled());
        }

        lock (_gate)
        {
            if (!_nodes.TryGetValue(path.Path, out Node? node))
            {
                return ValueTask.FromResult<ListResult>(new NotFound(path));
            }

            if (node.Kind != FileEntryKind.Directory)
            {
                return ValueTask.FromResult<ListResult>(new NotADirectory(path));
            }

            if (Fault(MemoryOp.List, path.Path, 0) is { } fault)
            {
                return ValueTask.FromResult<ListResult>(fault switch { MemoryFault.Denied => new Denied(path), MemoryFault.Unavailable => new Unavailable(path, UnavailableReason.ConnectionLost), _ => new Failed(path, 5) });
            }

            using var builder = new DirectoryListingBuilder();
            foreach ((string child, Node entry) in Children(path.Path))
            {
                FileEntryAttributes attributes = entry.LinkToDirectory ? FileEntryAttributes.LinkToDirectory : FileEntryAttributes.None;
                builder.Add(child.AsSpan(), entry.Kind, attributes, entry.Content.Count, entry.LastWrite);
            }

            return ValueTask.FromResult<ListResult>(new Listed(builder.Build(path)));
        }
    }

    public ValueTask<StatResult> StatAsync(VfsPath path, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Record($"stat {path.Path}");
            if (cancellationToken.IsCancellationRequested)
            {
                return ValueTask.FromResult<StatResult>(new Cancelled());
            }

            if (Fault(MemoryOp.Stat, path.Path, 0) is { } fault)
            {
                return ValueTask.FromResult<StatResult>(fault switch { MemoryFault.Denied => new Denied(path), MemoryFault.Unavailable => new Unavailable(path, UnavailableReason.ConnectionLost), _ => new Failed(path, 5) });
            }

            return ValueTask.FromResult<StatResult>(
                _nodes.TryGetValue(path.Path, out Node? node) ? new Found(Snap(path.Path, node) with { Path = path }) : new NotFound(path));
        }
    }

    public ValueTask<ResolveResult> ResolveAsync(VfsPath path, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Record($"resolve {path.Path}");
            if (cancellationToken.IsCancellationRequested)
            {
                return ValueTask.FromResult<ResolveResult>(new Cancelled());
            }

            // Follow any link along the path, prefix by prefix, as realpath does.
            string current = path.Path;
            for (int hops = 0; hops < 40; hops++)
            {
                string? followed = null;
                for (int end = current.IndexOf('/', 1, StringComparison.Ordinal); ; end = current.IndexOf('/', end + 1, StringComparison.Ordinal))
                {
                    string prefix = end < 0 ? current : current[..end];
                    if (_nodes.TryGetValue(prefix, out Node? node) && node.Target is { } target)
                    {
                        followed = end < 0 ? target : target + current[end..];
                        break;
                    }

                    if (end < 0)
                    {
                        break;
                    }
                }

                if (followed is null)
                {
                    return ValueTask.FromResult<ResolveResult>(
                        _nodes.ContainsKey(current) ? new Resolved(path with { Path = current }) : new NotFound(path));
                }

                current = followed;
            }

            return ValueTask.FromResult<ResolveResult>(new Failed(path, 62));   // ELOOP
        }
    }

    public ValueTask<OpenReadResult> OpenReadAsync(VfsPath path, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Record($"open {path.Path}");
            if (cancellationToken.IsCancellationRequested)
            {
                return ValueTask.FromResult<OpenReadResult>(new Cancelled());
            }

            if (Fault(MemoryOp.OpenRead, path.Path, 0) is { } fault)
            {
                return ValueTask.FromResult<OpenReadResult>(fault switch
                {
                    MemoryFault.Denied => new Denied(path),
                    MemoryFault.Locked => new Locked(path, null),
                    MemoryFault.Unavailable => new Unavailable(path, UnavailableReason.ConnectionLost),
                    _ => new Failed(path, 5),
                });
            }

            if (!_nodes.TryGetValue(path.Path, out Node? node))
            {
                return ValueTask.FromResult<OpenReadResult>(new NotFound(path));
            }

            if (node.Kind != FileEntryKind.File)
            {
                return ValueTask.FromResult<OpenReadResult>(new NotAFile(path));
            }

#pragma warning disable CA2000 // Ownership of the handle passes to the caller with the result.
            return ValueTask.FromResult<OpenReadResult>(new Opened(new Reader(this, path, [.. node.Content])));
#pragma warning restore CA2000
        }
    }

    // ---- IWritableFileSystemProvider ----

    /// <summary>
    /// When set, every create waits for it first, counted: a test sees how many creates are in flight at once, then
    /// opens it. Cancelling the call while it waits answers <see cref="Cancelled"/>.
    /// </summary>
    public Task? CreateGate { get; set; }

    /// <summary>Every create yields first, so files handled at once interleave on the thread pool.</summary>
    public bool YieldOnCreate { get; set; }

    /// <summary>
    /// Every create waits until a second one is in flight (10 s at most), so a test that needs files to overlap gets
    /// them: a yield alone did not on a two-core runner, where each create could finish before the next began.
    /// Only where the engine starts more than one file at once, or each create waits the full 10 s.
    /// </summary>
    public bool OverlapCreates { get; set; }

    /// <summary>Creates waiting at <see cref="CreateGate"/> now.</summary>
    public int AtCreateGate => Volatile.Read(ref _atCreateGate);

    /// <summary>The most creates in flight at once, gate or not.</summary>
    public int PeakCreates => Volatile.Read(ref _peakCreates);

    private readonly TaskCompletionSource _overlapped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _atCreateGate;
    private int _creating;
    private int _peakCreates;

    public async ValueTask<CreateFileResult> CreateFileAsync(VfsPath path, CancellationToken cancellationToken)
    {
        int creating = Interlocked.Increment(ref _creating);
        int peak;
        while (creating > (peak = Volatile.Read(ref _peakCreates)) && Interlocked.CompareExchange(ref _peakCreates, creating, peak) != peak)
        {
        }

        try
        {
            if (YieldOnCreate)
            {
                await Task.Yield();
            }

            if (OverlapCreates)
            {
                if (creating >= 2)
                {
                    _overlapped.TrySetResult();
                }

                await Task.WhenAny(_overlapped.Task, Task.Delay(TimeSpan.FromSeconds(10), CancellationToken.None)).ConfigureAwait(false);
            }

            if (CreateGate is { } gate)
            {
                Interlocked.Increment(ref _atCreateGate);
                try
                {
                    await Task.WhenAny(gate, Task.Delay(Timeout.Infinite, cancellationToken)).ConfigureAwait(false);
                }
                finally
                {
                    Interlocked.Decrement(ref _atCreateGate);
                }
            }

            return Create(path, cancellationToken);
        }
        finally
        {
            Interlocked.Decrement(ref _creating);
        }
    }

    private CreateFileResult Create(VfsPath path, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Record($"create {path.Path}");
            if (cancellationToken.IsCancellationRequested)
            {
                return new Cancelled();
            }

            if (Fault(MemoryOp.CreateFile, path.Path, 0) is { } fault)
            {
                return fault switch
                {
                    MemoryFault.Denied => new Denied(path),
                    MemoryFault.Locked => new Locked(path, null),
                    MemoryFault.NoSpace => new NoSpace(path),
                    MemoryFault.InvalidName => new InvalidName(path),
                    MemoryFault.Unavailable => new Unavailable(path, UnavailableReason.ConnectionLost),
                    _ => new Failed(path, 5),
                };
            }

            if (_nodes.ContainsKey(path.Path))
            {
                return new AlreadyExists(path);
            }

            if (!ParentIsDirectory(path.Path))
            {
                return new NotFound(path);
            }

            var node = new Node(FileEntryKind.File) { LastWrite = DateTime.UtcNow.Ticks, Mode = 0b110_100_100 };
            _nodes[path.Path] = node;
#pragma warning disable CA2000 // Ownership of the handle passes to the caller with the result.
            return new FileCreated(new Writer(this, path, node));
#pragma warning restore CA2000
        }
    }

    public ValueTask<CreateDirectoryResult> CreateDirectoryAsync(VfsPath path, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Record($"mkdir {path.Path}");
            if (cancellationToken.IsCancellationRequested)
            {
                return ValueTask.FromResult<CreateDirectoryResult>(new Cancelled());
            }

            if (Fault(MemoryOp.CreateDirectory, path.Path, 0) is { } fault)
            {
                return ValueTask.FromResult<CreateDirectoryResult>(fault switch
                {
                    MemoryFault.Denied => new Denied(path),
                    MemoryFault.NoSpace => new NoSpace(path),
                    MemoryFault.InvalidName => new InvalidName(path),
                    MemoryFault.Unavailable => new Unavailable(path, UnavailableReason.ConnectionLost),
                    MemoryFault.Locked or _ => new Failed(path, 5),
                });
            }

            if (_nodes.ContainsKey(path.Path))
            {
                return ValueTask.FromResult<CreateDirectoryResult>(new AlreadyExists(path));
            }

            if (!ParentIsDirectory(path.Path))
            {
                return ValueTask.FromResult<CreateDirectoryResult>(new NotFound(path));
            }

            _nodes[path.Path] = new Node(FileEntryKind.Directory) { LastWrite = DateTime.UtcNow.Ticks };
            return ValueTask.FromResult<CreateDirectoryResult>(new DirectoryCreated());
        }
    }

    public ValueTask<RenameResult> RenameAsync(VfsPath source, VfsPath target, RenameMode mode, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Record($"rename {source.Path} {target.Path} {mode}");
            if (cancellationToken.IsCancellationRequested)
            {
                return ValueTask.FromResult<RenameResult>(new Cancelled());
            }

            if (Fault(MemoryOp.Rename, source.Path, 0) is { } fault)
            {
                return ValueTask.FromResult<RenameResult>(fault switch
                {
                    MemoryFault.Denied => new Denied(source),
                    MemoryFault.Locked => new Locked(source, null),
                    MemoryFault.InvalidName => new InvalidName(target),
                    MemoryFault.Unavailable => new Unavailable(source, UnavailableReason.ConnectionLost),
                    _ => new Failed(source, 5),
                });
            }

            if (!_nodes.TryGetValue(source.Path, out Node? node))
            {
                return ValueTask.FromResult<RenameResult>(new NotFound(source));
            }

            if (Volume(source.Path) != Volume(target.Path))
            {
                return ValueTask.FromResult<RenameResult>(new CrossDevice());
            }

            if (!ParentIsDirectory(target.Path))
            {
                return ValueTask.FromResult<RenameResult>(new NotFound(target));
            }

            if (IsUnder(target.Path, source.Path))
            {
                return ValueTask.FromResult<RenameResult>(new Failed(source, 22));   // EINVAL: into its own subtree
            }

            bool sameEntry = _nodes.Comparer.Equals(source.Path, target.Path);
            if (!sameEntry && _nodes.TryGetValue(target.Path, out Node? existing))
            {
                if (mode == RenameMode.NoReplace || existing.Kind == FileEntryKind.Directory || node.Kind == FileEntryKind.Directory)
                {
                    return ValueTask.FromResult<RenameResult>(new AlreadyExists(target));
                }

                _used -= existing.Content.Count;
                _nodes.Remove(target.Path);
            }

            Move(source.Path, target.Path);
            return ValueTask.FromResult<RenameResult>(new Renamed());
        }
    }

    public ValueTask<DeleteResult> DeleteAsync(VfsPath path, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Record($"delete {path.Path}");
            if (cancellationToken.IsCancellationRequested)
            {
                return ValueTask.FromResult<DeleteResult>(new Cancelled());
            }

            if (Fault(MemoryOp.Delete, path.Path, 0) is { } fault)
            {
                return ValueTask.FromResult<DeleteResult>(fault switch
                {
                    MemoryFault.Denied => new Denied(path),
                    MemoryFault.Locked => new Locked(path, null),
                    MemoryFault.Unavailable => new Unavailable(path, UnavailableReason.ConnectionLost),
                    _ => new Failed(path, 5),
                });
            }

            if (!_nodes.TryGetValue(path.Path, out Node? node))
            {
                return ValueTask.FromResult<DeleteResult>(new NotFound(path));
            }

            if (node.Kind == FileEntryKind.Directory && Children(path.Path).Count > 0)
            {
                return ValueTask.FromResult<DeleteResult>(new NotEmpty(path));
            }

            _used -= node.Content.Count;
            _nodes.Remove(path.Path);
            return ValueTask.FromResult<DeleteResult>(new Deleted());
        }
    }

    // ---- trash ----

    public ValueTask<TrashResult> TrashAsync(VfsPath path, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Record($"trash {path.Path}");
            if (cancellationToken.IsCancellationRequested)
            {
                return ValueTask.FromResult<TrashResult>(new Cancelled());
            }

            if (!_nodes.ContainsKey(path.Path))
            {
                return ValueTask.FromResult<TrashResult>(new NotFound(path));
            }

            if (VolumesWithoutTrash.Contains(Volume(path.Path)))
            {
                return ValueTask.FromResult<TrashResult>(new NoTrash(path));
            }

            _nodes.TryAdd("/.trash", new Node(FileEntryKind.Directory));
            string token = "/.trash/" + Guid.NewGuid().ToString("N");
            Move(path.Path, token);
            return ValueTask.FromResult<TrashResult>(new Trashed(new TrashedEntry(path, token)));
        }
    }

    public ValueTask<RestoreResult> RestoreAsync(TrashedEntry entry, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Record($"restore {entry.Original.Path}");
            if (cancellationToken.IsCancellationRequested)
            {
                return ValueTask.FromResult<RestoreResult>(new Cancelled());
            }

            if (!_nodes.ContainsKey(entry.Token))
            {
                return ValueTask.FromResult<RestoreResult>(new NotFound(entry.Original));
            }

            if (_nodes.ContainsKey(entry.Original.Path))
            {
                return ValueTask.FromResult<RestoreResult>(new AlreadyExists(entry.Original));
            }

            Move(entry.Token, entry.Original.Path);
            return ValueTask.FromResult<RestoreResult>(new Restored());
        }
    }

    // ---- internals (call with _gate held) ----

    private void Record(string call)
    {
        Calls.Add(call);
        BeforeCall?.Invoke(call);
    }

    private MemoryFault? Fault(MemoryOp op, string path, long bytesSoFar)
    {
        foreach ((MemoryOp faultOp, string faultPath, MemoryFault fault, long afterBytes) in _faults)
        {
            if (faultOp == op && _nodes.Comparer.Equals(faultPath, path) && bytesSoFar >= afterBytes)
            {
                return fault;
            }
        }

        return null;
    }

    private List<(string Name, Node Node)> Children(string directory)
    {
        string prefix = directory == "/" ? "/" : directory + "/";
        List<(string, Node)> children = [];
        foreach ((string path, Node node) in _nodes)
        {
            if (path.Length > prefix.Length
                && path.StartsWith(prefix, _nodes.Comparer == StringComparer.Ordinal ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)
                && path.IndexOf('/', prefix.Length, StringComparison.Ordinal) < 0)
            {
                children.Add((path[prefix.Length..], node));
            }
        }

        return children;
    }

    private bool ParentIsDirectory(string path)
    {
        int slash = path.AsSpan().LastIndexOf('/');
        string parent = slash <= 0 ? "/" : path[..slash];
        return _nodes.TryGetValue(parent, out Node? node) && node.Kind == FileEntryKind.Directory;
    }

    private bool IsUnder(string path, string ancestor) =>
        path.Length > ancestor.Length
        && path[ancestor.Length] == '/'
        && _nodes.Comparer.Equals(path[..ancestor.Length], ancestor);

    private void Move(string from, string to)
    {
        List<string> moving = [];
        foreach (string path in _nodes.Keys)
        {
            if (_nodes.Comparer.Equals(path, from) || IsUnder(path, from))
            {
                moving.Add(path);
            }
        }

        List<(string, Node)> moved = [];
        foreach (string path in moving)
        {
            moved.Add((to + path[from.Length..], _nodes[path]));
            _nodes.Remove(path);
        }

        foreach ((string path, Node node) in moved)
        {
            _nodes[path] = node;
        }
    }

    private EntrySnapshot Snap(string path, Node node) =>
        new(
            Path(path),
            node.Kind,
            node.LinkToDirectory ? FileEntryAttributes.LinkToDirectory : FileEntryAttributes.None,
            node.Content.Count,
            node.LastWrite,
            node.Mode,
            new EntryIdentity(1, node.Id));

    private static string Volume(string path)
    {
        int next = path.IndexOf('/', 1, StringComparison.Ordinal);
        return next < 0 ? path : path[..next];
    }

    private sealed class Node(FileEntryKind kind)
    {
        private static ulong s_next;

        public ulong Id { get; } = Interlocked.Increment(ref s_next);

        public FileEntryKind Kind { get; } = kind;

        public List<byte> Content { get; init; } = [];

        public long LastWrite { get; set; }

        public int? Mode { get; set; }

        public bool LinkToDirectory { get; init; }

        public string? Target { get; init; }
    }

    private sealed class Reader(MemoryFileSystem owner, VfsPath path, byte[] content) : IReadHandle
    {
        private int _position;

        public ValueTask<ReadResult> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return ValueTask.FromResult<ReadResult>(new Cancelled());
            }

            lock (owner._gate)
            {
                if (owner.Fault(MemoryOp.Read, path.Path, _position) is { } fault)
                {
                    return ValueTask.FromResult<ReadResult>(fault == MemoryFault.Unavailable ? new Unavailable(path, UnavailableReason.ConnectionLost) : new Failed(path, 5));
                }
            }

            int count = Math.Min(Math.Min(buffer.Length, owner.ReadChunk), content.Length - _position);
            content.AsSpan(_position, count).CopyTo(buffer.Span);
            _position += count;
            return ValueTask.FromResult<ReadResult>(new BytesRead(count));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Writer(MemoryFileSystem owner, VfsPath path, Node node) : IWriteHandle
    {
        public ValueTask<WriteResult> WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return ValueTask.FromResult<WriteResult>(new Cancelled());
            }

            lock (owner._gate)
            {
                if (owner.Fault(MemoryOp.Write, path.Path, node.Content.Count + buffer.Length) is { } fault)
                {
                    return ValueTask.FromResult<WriteResult>(fault switch { MemoryFault.NoSpace => new NoSpace(path), MemoryFault.Unavailable => new Unavailable(path, UnavailableReason.ConnectionLost), _ => new Failed(path, 5) });
                }

                if (owner._used + buffer.Length > owner.Capacity)
                {
                    return ValueTask.FromResult<WriteResult>(new NoSpace(path));
                }

                node.Content.AddRange(buffer.Span);
                owner._used += buffer.Length;
                return ValueTask.FromResult<WriteResult>(new Written());
            }
        }

        public ValueTask<CommitResult> CommitAsync(EntrySnapshot source, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return ValueTask.FromResult<CommitResult>(new Cancelled());
            }

            lock (owner._gate)
            {
                if (owner.Fault(MemoryOp.Commit, path.Path, 0) is { } fault)
                {
                    return ValueTask.FromResult<CommitResult>(fault switch { MemoryFault.NoSpace => new NoSpace(path), MemoryFault.Unavailable => new Unavailable(path, UnavailableReason.ConnectionLost), _ => new Failed(path, 5) });
                }

                node.LastWrite = source.LastWriteUtcTicks;
                node.Mode = source.UnixMode;
                return ValueTask.FromResult<CommitResult>(new Committed());
            }
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
