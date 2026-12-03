using Renci.SshNet;
using Renci.SshNet.Sftp;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Plugin.Sftp.Sessions;

namespace Tekium.Commander.Plugin.Sftp.Files;

/// <summary>
/// Folders on SFTP servers (docs/adr/0023). Each call takes its server's shared connection. SSH.NET resolves every path
/// it is given with the server's realpath, which follows links: so deletes and renames act on the entry
/// <see cref="SftpEntry"/> found, whose own calls resolve nothing.
/// </summary>
internal sealed class SftpFileSystem(SftpSessions sessions) : IWritableFileSystemProvider
{
    public string Scheme => SftpModule.SchemeName;

    public FileSystemCapabilities Capabilities => FileSystemCapabilities.None;

    /// <summary>
    /// Requests from several calls go out together on the one connection, as a listing's links already do (docs/adr/0023
    /// §7). Safe alongside each other: a connection retired under them waits for them (docs/adr/0024 §5), and their
    /// uploads share one budget (§6).
    /// </summary>
    public int MaxConcurrentTransfers => 16;

    /// <summary>Every request is a round trip: files at once overlap them (docs/adr/0024).</summary>
    public bool GainsFromConcurrentTransfers => true;

    /// <summary>Links whose target is asked at once: a few round trips for hundreds of links, a modest load on the server.</summary>
    private const int LinkProbes = 32;

    public async ValueTask<ListResult> ListAsync(VfsPath path, CancellationToken cancellationToken)
    {
        (SessionLease? lease, UnavailableReason? refused) = await LeaseAsync(path, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return refused is { } reason ? new Unavailable(path, reason) : new Cancelled();
        }

        using SessionLease held = lease;
        SftpClient client = lease.Client;

        try
        {
            // SSH.NET builds an object per entry (invariant 4 cannot hold here: docs/adr/0023). Ours stays packed.
            using var builder = new DirectoryListingBuilder();
            List<ISftpFile>? links = null;
            await foreach (ISftpFile entry in client.ListDirectoryAsync(path.Path, cancellationToken).ConfigureAwait(false))
            {
                string name = entry.Name;
                if (name is "." or "..")
                {
                    continue;
                }

                if (entry.IsSymbolicLink)
                {
                    (links ??= []).Add(entry);   // where it leads is asked below, for all links at once
                    continue;
                }

                builder.Add(name.AsSpan(), SftpEntry.Kind(entry, isLink: false), SftpEntry.Traits(name, false), entry.Length, entry.LastWriteTimeUtc.Ticks);
            }

            if (links is not null)
            {
                bool[] toDirectory = await LeadToDirectoriesAsync(client, links, cancellationToken).ConfigureAwait(false);
                for (int i = 0; i < links.Count; i++)
                {
                    ISftpFile link = links[i];
                    builder.Add(link.Name.AsSpan(), FileEntryKind.SymbolicLink, SftpEntry.Traits(link.Name, toDirectory[i]), link.Length, link.LastWriteTimeUtc.Ticks);
                }
            }

            return new Listed(builder.Build(path));
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception, client))
        {
            SftpFailure failure = sessions.Classify(client, exception);
            // OpenSSH answers "no such file" for listing a file: ask what is there.
            if (failure.Fault == SftpFault.NotFound && await ExistsAsync(client, path.Path).ConfigureAwait(false))
            {
                return new NotADirectory(path);
            }

            return failure.Fault switch
            {
                SftpFault.NotFound => new NotFound(path),
                SftpFault.Denied => new Denied(path),
                SftpFault.Lost => new Unavailable(path, UnavailableReason.ConnectionLost),
                SftpFault.Cancelled => new Cancelled(),
                SftpFault.Failure => new Failed(path, failure.Code),
                _ => throw new ArgumentOutOfRangeException(nameof(path), failure.Fault, null),
            };
        }
    }

    public async ValueTask<StatResult> StatAsync(VfsPath path, CancellationToken cancellationToken)
    {
        (SessionLease? lease, UnavailableReason? refused) = await LeaseAsync(path, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return refused is { } reason ? new Unavailable(path, reason) : new Cancelled();
        }

        using SessionLease held = lease;
        SftpClient client = lease.Client;

        try
        {
            return await SftpEntry.ProbeAsync(client, path.Path, cancellationToken).ConfigureAwait(false) is { } entry
                ? new Found(entry.Snapshot(path))
                : new NotFound(path);
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception, client))
        {
            SftpFailure failure = sessions.Classify(client, exception);
            return failure.Fault switch
            {
                SftpFault.NotFound => new NotFound(path),
                SftpFault.Denied => new Denied(path),
                SftpFault.Lost => new Unavailable(path, UnavailableReason.ConnectionLost),
                SftpFault.Cancelled => new Cancelled(),
                SftpFault.Failure => new Failed(path, failure.Code),
                _ => throw new ArgumentOutOfRangeException(nameof(path), failure.Fault, null),
            };
        }
    }

    public async ValueTask<OpenReadResult> OpenReadAsync(VfsPath path, CancellationToken cancellationToken)
    {
        (SessionLease? lease, UnavailableReason? refused) = await LeaseAsync(path, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return refused is { } reason ? new Unavailable(path, reason) : new Cancelled();
        }

        using SessionLease held = lease;
        SftpClient client = lease.Client;

        try
        {
            // Reading follows links, as it does on disk. OpenSSH opens a folder without complaint, so check first.
            SftpFileAttributes attributes = await client.GetAttributesAsync(path.Path, cancellationToken).ConfigureAwait(false);
            if (!attributes.IsRegularFile)
            {
                return new NotAFile(path);
            }

            SftpFileStream stream = await client.OpenAsync(path.Path, FileMode.Open, FileAccess.Read, cancellationToken).ConfigureAwait(false);
#pragma warning disable CA2000 // Ownership of the handle passes to the caller with the result.
            return new Opened(new SftpReadHandle(sessions, lease.Hold(), stream, path, attributes.Size));
#pragma warning restore CA2000
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception, client))
        {
            SftpFailure failure = sessions.Classify(client, exception);
            return failure.Fault switch
            {
                SftpFault.NotFound => new NotFound(path),
                SftpFault.Denied => new Denied(path),
                SftpFault.Lost => new Unavailable(path, UnavailableReason.ConnectionLost),
                SftpFault.Cancelled => new Cancelled(),
                SftpFault.Failure => new Failed(path, failure.Code),
                _ => throw new ArgumentOutOfRangeException(nameof(path), failure.Fault, null),
            };
        }
    }

    /// <summary>
    /// Written under a temporary name in the same folder, and given its name only when committed (docs/adr/0023): a
    /// copy cut off by a lost connection must never leave a truncated file that looks like the real one, newer than
    /// its source, which a later "overwrite older" would keep.
    /// </summary>
    public async ValueTask<CreateFileResult> CreateFileAsync(VfsPath path, CancellationToken cancellationToken)
    {
        (SessionLease? lease, UnavailableReason? refused) = await LeaseAsync(path, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return refused is { } reason ? new Unavailable(path, reason) : new Cancelled();
        }

        using SessionLease held = lease;
        SftpClient client = lease.Client;

        try
        {
            // The cheap check: anything realpath reaches. A link to nothing is not seen here (it would cost a listing
            // per file created); the commit's rename, which never replaces, refuses it then.
            if (await client.ExistsAsync(path.Path, cancellationToken).ConfigureAwait(false))
            {
                return new AlreadyExists(path);
            }

            string part = RemotePaths.Join(RemotePaths.Parent(path.Path) ?? "/", SftpWriteHandle.PartName());
            // Opening is not cancellable once sent (the upload owns the remote file): bounded by the operation timeout.
#pragma warning disable CA2000 // Ownership of the handle passes to the caller with the result.
            return new FileCreated(await SftpWriteHandle.OpenAsync(sessions, lease, path, part).ConfigureAwait(false));
#pragma warning restore CA2000
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception, client))
        {
            SftpFailure failure = sessions.Classify(client, exception);
            return failure.Fault switch
            {
                SftpFault.NotFound => new NotFound(path),
                SftpFault.Denied => new Denied(path),
                SftpFault.Lost => new Unavailable(path, UnavailableReason.ConnectionLost),
                SftpFault.Cancelled => new Cancelled(),
                SftpFault.Failure => new Failed(path, failure.Code),
                _ => throw new ArgumentOutOfRangeException(nameof(path), failure.Fault, null),
            };
        }
    }

    public async ValueTask<CreateDirectoryResult> CreateDirectoryAsync(VfsPath path, CancellationToken cancellationToken)
    {
        (SessionLease? lease, UnavailableReason? refused) = await LeaseAsync(path, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return refused is { } reason ? new Unavailable(path, reason) : new Cancelled();
        }

        using SessionLease held = lease;
        SftpClient client = lease.Client;

        try
        {
            await client.CreateDirectoryAsync(path.Path, cancellationToken).ConfigureAwait(false);
            return new DirectoryCreated();
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception, client))
        {
            SftpFailure failure = sessions.Classify(client, exception);
            if (failure.Fault == SftpFault.Failure && await ExistsAsync(client, path.Path).ConfigureAwait(false))
            {
                return new AlreadyExists(path);
            }

            return failure.Fault switch
            {
                SftpFault.NotFound => new NotFound(path),
                SftpFault.Denied => new Denied(path),
                SftpFault.Lost => new Unavailable(path, UnavailableReason.ConnectionLost),
                SftpFault.Cancelled => new Cancelled(),
                SftpFault.Failure => new Failed(path, failure.Code),
                _ => throw new ArgumentOutOfRangeException(nameof(path), failure.Fault, null),
            };
        }
    }

    public async ValueTask<RenameResult> RenameAsync(VfsPath source, VfsPath target, RenameMode mode, CancellationToken cancellationToken)
    {
        (SessionLease? lease, UnavailableReason? refused) = await LeaseAsync(source, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return refused is { } reason ? new Unavailable(source, reason) : new Cancelled();
        }

        using SessionLease held = lease;
        SftpClient client = lease.Client;

        try
        {
            if (await SftpEntry.ProbeAsync(client, source.Path, cancellationToken).ConfigureAwait(false) is not { } from)
            {
                return new NotFound(source);
            }

            if (mode == RenameMode.Replace && await SftpEntry.ProbeAsync(client, target.Path, cancellationToken).ConfigureAwait(false) is { } taken)
            {
                if (taken.IsDirectory)
                {
                    return new AlreadyExists(target);
                }

                if (!from.IsLink && !taken.IsLink)
                {
                    // Neither end is a link, so resolving them changes nothing: one atomic replace. SSH.NET has no
                    // replace by entry, so this is the one call by path; the race is narrowed, not closed.
                    await Task.Run(() => client.RenameFile(source.Path, target.Path, isPosix: true), cancellationToken).ConfigureAwait(false);
                    return new Renamed();
                }

                // A link at either end: SSH.NET's replace would act on what it points to. Not atomic (docs/adr/0023).
                await taken.Own.DeleteAsync(cancellationToken).ConfigureAwait(false);
            }

            // By the entry, for the same reason as delete. Only the target is resolved, and a plain rename refuses an
            // existing name, a link included.
            await Task.Run(() => from.Own.MoveTo(target.Path), cancellationToken).ConfigureAwait(false);

            return new Renamed();
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception, client))
        {
            SftpFailure failure = sessions.Classify(client, exception);
            if (failure.Fault == SftpFault.Failure)
            {
                // Plain rename never replaces: a taken name is a failure. Otherwise OpenSSH's failure is most likely
                // another file system on the server, and the engine then copies (docs/adr/0013).
                return await ExistsAsync(client, target.Path).ConfigureAwait(false) ? new AlreadyExists(target) : new CrossDevice();
            }

            return failure.Fault switch
            {
                SftpFault.NotFound => new NotFound(source),
                SftpFault.Denied => new Denied(source),
                SftpFault.Lost => new Unavailable(source, UnavailableReason.ConnectionLost),
                SftpFault.Cancelled => new Cancelled(),
                _ => throw new ArgumentOutOfRangeException(nameof(source), failure.Fault, null),
            };
        }
    }

    public async ValueTask<ResolveResult> ResolveAsync(VfsPath path, CancellationToken cancellationToken)
    {
        (SessionLease? lease, UnavailableReason? refused) = await LeaseAsync(path, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return refused is { } reason ? new Unavailable(path, reason) : new Cancelled();
        }

        using SessionLease held = lease;
        SftpClient client = lease.Client;

        try
        {
            // The server's realpath: what SSH.NET does to every path, wanted here.
            ISftpFile real = await client.GetAsync(path.Path, cancellationToken).ConfigureAwait(false);
            return new Resolved(path with { Path = real.FullName });
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception, client))
        {
            SftpFailure failure = sessions.Classify(client, exception);
            return failure.Fault switch
            {
                SftpFault.NotFound => new NotFound(path),
                SftpFault.Denied => new Denied(path),
                SftpFault.Lost => new Unavailable(path, UnavailableReason.ConnectionLost),
                SftpFault.Cancelled => new Cancelled(),
                SftpFault.Failure => new Failed(path, failure.Code),
                _ => throw new ArgumentOutOfRangeException(nameof(path), failure.Fault, null),
            };
        }
    }

    public async ValueTask<DeleteResult> DeleteAsync(VfsPath path, CancellationToken cancellationToken)
    {
        (SessionLease? lease, UnavailableReason? refused) = await LeaseAsync(path, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return refused is { } reason ? new Unavailable(path, reason) : new Cancelled();
        }

        using SessionLease held = lease;
        SftpClient client = lease.Client;

        try
        {
            if (await SftpEntry.ProbeAsync(client, path.Path, cancellationToken).ConfigureAwait(false) is not { } entry)
            {
                return new NotFound(path);
            }

            // By the entry, never by path: the server removes that name and resolves nothing, so a file swapped for a
            // link since the probe takes the link, not what it points to. A folder goes the same way, with rmdir.
            await entry.Own.DeleteAsync(cancellationToken).ConfigureAwait(false);

            return new Deleted();
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception, client))
        {
            SftpFailure failure = sessions.Classify(client, exception);
            if (failure.Fault == SftpFault.Failure && await HasEntriesAsync(client, path.Path).ConfigureAwait(false))
            {
                return new NotEmpty(path);
            }

            return failure.Fault switch
            {
                SftpFault.NotFound => new NotFound(path),
                SftpFault.Denied => new Denied(path),
                SftpFault.Lost => new Unavailable(path, UnavailableReason.ConnectionLost),
                SftpFault.Cancelled => new Cancelled(),
                SftpFault.Failure => new Failed(path, failure.Code),
                _ => throw new ArgumentOutOfRangeException(nameof(path), failure.Fault, null),
            };
        }
    }

    /// <summary>A use of the path's server, held for the call (docs/adr/0024 §5), or why there is none.</summary>
    private async ValueTask<(SessionLease? Lease, UnavailableReason? Refused)> LeaseAsync(VfsPath path, CancellationToken cancellationToken)
    {
        if (path.Authority is not { } authority)
        {
            return (null, UnavailableReason.Unreachable);   // an sftp path always names its server (docs/adr/0022)
        }

        (SessionLease? lease, ConnectResult session) = await sessions.LeaseAsync(authority, cancellationToken).ConfigureAwait(false);
        return session switch
        {
            Connected => (lease, null),
            ConnectRefused refused => (null, refused.Reason),
            Cancelled => (null, null),
        };
    }

    /// <summary>
    /// Whether each link leads to a folder: two requests each (SSH.NET's realpath, then a stat), sent for up to
    /// <see cref="LinkProbes"/> links at once on the one connection (docs/adr/0023 §7). One at a time, 1 000 links
    /// were 2 000 round trips. The first failure that is not about one link (a lost connection, a cancellation) ends
    /// them all and the listing with it.
    /// </summary>
    private static async Task<bool[]> LeadToDirectoriesAsync(SftpClient client, List<ISftpFile> links, CancellationToken cancellationToken)
    {
        bool[] toDirectory = new bool[links.Count];
        var options = new ParallelOptions { MaxDegreeOfParallelism = LinkProbes, CancellationToken = cancellationToken };
        await Parallel.ForAsync(0, links.Count, options, async (i, token) =>
            toDirectory[i] = await LeadsToDirectoryAsync(client, links[i].FullName, token).ConfigureAwait(false)).ConfigureAwait(false);
        return toDirectory;
    }

    private static async Task<bool> LeadsToDirectoryAsync(SftpClient client, string link, CancellationToken cancellationToken)
    {
        try
        {
            return (await client.GetAttributesAsync(link, cancellationToken).ConfigureAwait(false)).IsDirectory;
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception, client) && SftpFailure.Of(exception).Fault is SftpFault.NotFound or SftpFault.Denied or SftpFault.Failure)
        {
            return false;   // a link to nothing, or to somewhere we may not look: shown as a link to a file
        }
    }

    /// <summary>
    /// What a failure meant, asked of the server. Not cancellable: it answers a call that already ended, and a dropped
    /// connection answers at once.
    /// </summary>
    private static async Task<bool> ExistsAsync(SftpClient client, string path)
    {
        try
        {
            return await SftpEntry.ProbeAsync(client, path, CancellationToken.None).ConfigureAwait(false) is not null;
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception, client))
        {
            return false;   // cannot tell: the original failure stands
        }
    }

    private static async Task<bool> HasEntriesAsync(SftpClient client, string path)
    {
        try
        {
            await foreach (ISftpFile entry in client.ListDirectoryAsync(path, CancellationToken.None).ConfigureAwait(false))
            {
                if (entry.Name is not "." and not "..")
                {
                    return true;
                }
            }

            return false;
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception, client))
        {
            return false;   // cannot tell: the original failure stands
        }
    }
}
