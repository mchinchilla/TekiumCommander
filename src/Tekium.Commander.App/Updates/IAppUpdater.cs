namespace Tekium.Commander.App.Updates;

/// <summary>
/// The app updating itself (docs/adr/0032). The app knows only this; the package's updater lives in Host
/// (invariant 5). Every expected outcome, the network failing included, is a result.
/// </summary>
internal interface IAppUpdater
{
    /// <summary>Whether this copy can update itself. May touch the disk: call it off the UI thread the first time.</summary>
    UpdaterState State { get; }

    Task<UpdateCheck> CheckAsync(CancellationToken cancellationToken);

    /// <param name="update">What <see cref="CheckAsync"/> found.</param>
    /// <param name="progress">Percent done, 0 to 100, on any thread.</param>
    /// <param name="cancellationToken">Stops the download.</param>
    Task<UpdateDownload> DownloadAsync(UpdateAvailable update, Action<int> progress, CancellationToken cancellationToken);

    /// <summary>Ends the app now, installs, and starts it again with <paramref name="arguments"/>.</summary>
    UpdateApply RestartToApply(UpdateDownloaded update, string[] arguments);

    /// <summary>Installs once the app has ended by itself, without starting it again.</summary>
    UpdateApply ApplyOnExit(UpdateDownloaded update);
}
