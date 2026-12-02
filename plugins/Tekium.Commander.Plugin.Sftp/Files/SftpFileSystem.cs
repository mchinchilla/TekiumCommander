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
/// it is given with the server's realpath, which follows links: so nothing here deletes, renames or replaces by a path
/// that might be a link. <see cref="SftpEntry"/> finds out first, and a link is acted on through its listed entry.
/// </summary>
internal sealed class SftpFileSystem(SftpSessions sessions) : IWritableFileSystemProvider
{
    public string Scheme => SftpModule.SchemeName;

    public FileSystemCapabilities Capabilities => FileSystemCapabilities.None;

    public async ValueTask<ListResult> ListAsync(VfsPath path, CancellationToken cancellationToken)
    {
        (SftpClient? client, UnavailableReason? refused) = await ClientAsync(path, cancellationToken).ConfigureAwait(false);
        if (client is null)
        {
            return refused is { } reason ? new Unavailable(path, reason) : new Cancelled();
        }

        try
        {
            // SSH.NET builds an object per entry (invariant 4 cannot hold here: docs/adr/0023). Ours stays packed.
            using var builder = new DirectoryListingBuilder();
            await foreach (ISftpFile entry in client.ListDirectoryAsync(path.Path, cancellationToken).ConfigureAwait(false))
            {
                string name = entry.Name;
                if (name is "." or "..")
                {
                    continue;
                }

                bool toDirectory = entry.IsSymbolicLink && await LeadsToDirectoryAsync(client, entry.FullName, cancellationToken).ConfigureAwait(false);
                builder.Add(
                    name.AsSpan(),
                    SftpEntry.Kind(entry, entry.IsSymbolicLink),
                    SftpEntry.Traits(name, toDirectory),
                    entry.Length,
                    entry.LastWriteTimeUtc.Ticks);
            }

            return new Listed(builder.Build(path));
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception))
        {
            SftpFailure failure = SftpFailure.Of(exception);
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
        (SftpClient? client, UnavailableReason? refused) = await ClientAsync(path, cancellationToken).ConfigureAwait(false);
        if (client is null)
        {
            return refused is { } reason ? new Unavailable(path, reason) : new Cancelled();
        }

        try
        {
            return await SftpEntry.ProbeAsync(client, path.Path, cancellationToken).ConfigureAwait(false) is { } entry
                ? new Found(entry.Snapshot(path))
                : new NotFound(path);
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception))
        {
            SftpFailure failure = SftpFailure.Of(exception);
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
        (SftpClient? client, UnavailableReason? refused) = await ClientAsync(path, cancellationToken).ConfigureAwait(false);
        if (client is null)
        {
            return refused is { } reason ? new Unavailable(path, reason) : new Cancelled();
        }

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
            return new Opened(new SftpReadHandle(stream, path, attributes.Size));
#pragma warning restore CA2000
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception))
        {
            SftpFailure failure = SftpFailure.Of(exception);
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

    public async ValueTask<CreateFileResult> CreateFileAsync(VfsPath path, CancellationToken cancellationToken)
    {
        (SftpClient? client, UnavailableReason? refused) = await ClientAsync(path, cancellationToken).ConfigureAwait(false);
        if (client is null)
        {
            return refused is { } reason ? new Unavailable(path, reason) : new Cancelled();
        }

        try
        {
            // Exclusive: the server refuses an existing name, a link included, even one to nothing.
            SftpFileStream stream = await client.OpenAsync(path.Path, FileMode.CreateNew, FileAccess.Write, cancellationToken).ConfigureAwait(false);
#pragma warning disable CA2000 // Ownership of the handle passes to the caller with the result.
            return new FileCreated(new SftpWriteHandle(client, stream, path));
#pragma warning restore CA2000
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception))
        {
            SftpFailure failure = SftpFailure.Of(exception);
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

    public async ValueTask<CreateDirectoryResult> CreateDirectoryAsync(VfsPath path, CancellationToken cancellationToken)
    {
        (SftpClient? client, UnavailableReason? refused) = await ClientAsync(path, cancellationToken).ConfigureAwait(false);
        if (client is null)
        {
            return refused is { } reason ? new Unavailable(path, reason) : new Cancelled();
        }

        try
        {
            await client.CreateDirectoryAsync(path.Path, cancellationToken).ConfigureAwait(false);
            return new DirectoryCreated();
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception))
        {
            SftpFailure failure = SftpFailure.Of(exception);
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
        (SftpClient? client, UnavailableReason? refused) = await ClientAsync(source, cancellationToken).ConfigureAwait(false);
        if (client is null)
        {
            return refused is { } reason ? new Unavailable(source, reason) : new Cancelled();
        }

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
                    // Neither end is a link, so resolving them changes nothing: one atomic replace.
                    await Task.Run(() => client.RenameFile(source.Path, target.Path, isPosix: true), cancellationToken).ConfigureAwait(false);
                    return new Renamed();
                }

                // A link at either end: SSH.NET's replace would act on what it points to. Not atomic (docs/adr/0023).
                await taken.Own.DeleteAsync(cancellationToken).ConfigureAwait(false);
            }

            if (from.IsLink)
            {
                await Task.Run(() => from.Own.MoveTo(target.Path), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await client.RenameFileAsync(source.Path, target.Path, cancellationToken).ConfigureAwait(false);
            }

            return new Renamed();
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception))
        {
            SftpFailure failure = SftpFailure.Of(exception);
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
        (SftpClient? client, UnavailableReason? refused) = await ClientAsync(path, cancellationToken).ConfigureAwait(false);
        if (client is null)
        {
            return refused is { } reason ? new Unavailable(path, reason) : new Cancelled();
        }

        try
        {
            // The server's realpath: what SSH.NET does to every path, wanted here.
            ISftpFile real = await client.GetAsync(path.Path, cancellationToken).ConfigureAwait(false);
            return new Resolved(path with { Path = real.FullName });
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception))
        {
            SftpFailure failure = SftpFailure.Of(exception);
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
        (SftpClient? client, UnavailableReason? refused) = await ClientAsync(path, cancellationToken).ConfigureAwait(false);
        if (client is null)
        {
            return refused is { } reason ? new Unavailable(path, reason) : new Cancelled();
        }

        try
        {
            if (await SftpEntry.ProbeAsync(client, path.Path, cancellationToken).ConfigureAwait(false) is not { } entry)
            {
                return new NotFound(path);
            }

            if (entry.IsLink)
            {
                await entry.Own.DeleteAsync(cancellationToken).ConfigureAwait(false);   // the link, by its own entry
            }
            else if (entry.IsDirectory)
            {
                await client.DeleteDirectoryAsync(path.Path, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await client.DeleteFileAsync(path.Path, cancellationToken).ConfigureAwait(false);
            }

            return new Deleted();
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception))
        {
            SftpFailure failure = SftpFailure.Of(exception);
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

    private async ValueTask<(SftpClient? Client, UnavailableReason? Refused)> ClientAsync(VfsPath path, CancellationToken cancellationToken)
    {
        if (path.Authority is not { } authority)
        {
            return (null, UnavailableReason.Unreachable);   // an sftp path always names its server (docs/adr/0022)
        }

        ConnectResult session = await sessions.GetAsync(authority, cancellationToken).ConfigureAwait(false);
        return session switch
        {
            Connected connected => (connected.Client, null),
            ConnectRefused refused => (null, refused.Reason),
            Cancelled => (null, null),
        };
    }

    private static async Task<bool> LeadsToDirectoryAsync(SftpClient client, string link, CancellationToken cancellationToken)
    {
        try
        {
            return (await client.GetAttributesAsync(link, cancellationToken).ConfigureAwait(false)).IsDirectory;
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception) && SftpFailure.Of(exception).Fault is SftpFault.NotFound or SftpFault.Denied or SftpFault.Failure)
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
        catch (Exception exception) when (SftpFailure.IsExpected(exception))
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
        catch (Exception exception) when (SftpFailure.IsExpected(exception))
        {
            return false;   // cannot tell: the original failure stands
        }
    }
}
