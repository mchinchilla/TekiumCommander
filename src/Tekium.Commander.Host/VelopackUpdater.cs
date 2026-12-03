using System.ComponentModel;
using System.Text.Json;
using Tekium.Commander.App.Updates;
using Velopack;
using Velopack.Exceptions;
using Velopack.Locators;

namespace Tekium.Commander.Host;

/// <summary>
/// <see cref="IAppUpdater"/> over Velopack (docs/adr/0032). Velopack throws for what is an expected outcome here (no
/// network, a feed that does not parse, a package whose checksum does not match, a folder it cannot write); each is
/// turned into a result at this boundary, with the system's words, and never into a bare false.
/// </summary>
/// <param name="feed">The address of the releases, or none: then nothing is created and nothing is asked.</param>
internal sealed class VelopackUpdater(string? feed) : IAppUpdater
{
    private readonly Lock _gate = new();
    private UpdateManager? _manager;
    private UpdaterState? _state;
    private UpdateInfo? _found;

    public UpdaterState State
    {
        get
        {
            lock (_gate)
            {
                return _state ??= Locate();
            }
        }
    }

    public async Task<UpdateCheck> CheckAsync(CancellationToken cancellationToken)
    {
#pragma warning disable CA1508 // Its flow analysis predates unions: every arm is reachable.
        UpdateCheck? unavailable = State switch
        {
            UpdatesNoFeed none => none,
            UpdatesNotInstalled not => not,
            UpdatesInstalled => null,
            null => throw new InvalidOperationException("No updater state."),
        };
#pragma warning restore CA1508
        if (unavailable is { } answer)
        {
            return answer;
        }

        UpdateManager manager = _manager!;
        try
        {
            UpdateInfo? found = await manager.CheckForUpdatesAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
            if (found is null)
            {
                return new UpToDate(manager.CurrentVersion?.ToString() ?? string.Empty);
            }

            lock (_gate)
            {
                _found = found;
            }

            return new UpdateAvailable(found.TargetFullRelease.Version.ToString(), found.TargetFullRelease.Size);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new UpdateCancelled();
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            return new UpdateFailed(exception.Message);
        }
    }

    public async Task<UpdateDownload> DownloadAsync(UpdateAvailable update, Action<int> progress, CancellationToken cancellationToken)
    {
        UpdateInfo? found;
        lock (_gate)
        {
            found = _found;
        }

        if (_manager is not { } manager || found is null || found.TargetFullRelease.Version.ToString() != update.Version)
        {
            throw new InvalidOperationException("Download asked for an update the last check did not find.");
        }

        try
        {
            await manager.DownloadUpdatesAsync(found, progress, cancellationToken).ConfigureAwait(false);
            return new UpdateDownloaded(update.Version);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new UpdateCancelled();
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            return new UpdateFailed(exception.Message);
        }
    }

    public UpdateApply RestartToApply(UpdateDownloaded update, string[] arguments) =>
        Apply(update, (manager, asset) => manager.ApplyUpdatesAndRestart(asset, arguments));

    public UpdateApply ApplyOnExit(UpdateDownloaded update) =>
        Apply(update, static (manager, asset) => manager.WaitExitThenApplyUpdates(asset, silent: true, restart: false, []));

    private UpdateApply Apply(UpdateDownloaded update, Action<UpdateManager, VelopackAsset> apply)
    {
        UpdateInfo? found;
        lock (_gate)
        {
            found = _found;
        }

        if (_manager is not { } manager || found is null || found.TargetFullRelease.Version.ToString() != update.Version)
        {
            throw new InvalidOperationException("Install asked for an update that was not downloaded.");
        }

        try
        {
            apply(manager, found.TargetFullRelease);
            return new UpdateApplying();
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            return new UpdateFailed(exception.Message);
        }
    }

    private UpdaterState Locate()
    {
        if (feed is null)
        {
            return new UpdatesNoFeed();
        }

        try
        {
            // Our own locator: Velopack's default one exists only after VelopackApp.Run(), which the app calls only
            // for the installer's hooks; on every start it cost 20 ms (docs/adr/0030).
            var manager = new UpdateManager(feed, null, VelopackLocator.CreateDefaultForPlatform());
            if (!manager.IsInstalled || manager.CurrentVersion is not { } version)
            {
                return new UpdatesNotInstalled();
            }

            _manager = manager;
            return new UpdatesInstalled(version.ToString());
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            System.Diagnostics.Trace.TraceWarning("updates: the package's updater could not start: {0}", exception.Message);
            return new UpdatesNotInstalled();
        }
    }

    /// <summary>What the network, the disk, the feed or a package can do; anything else is a bug and goes on up.</summary>
    private static bool IsExpected(Exception exception) =>
        exception is HttpRequestException or IOException or UnauthorizedAccessException or JsonException
            or ChecksumFailedException or NotInstalledException or AcquireLockFailedException or Win32Exception
            or TimeoutException or TaskCanceledException;
}
