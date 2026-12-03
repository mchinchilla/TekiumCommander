using Tekium.Commander.App.Updates;

namespace Tekium.Commander.App.Tests.Updates;

/// <summary>An updater that answers what the test says and records what it was asked.</summary>
internal sealed class ScriptedUpdater : IAppUpdater
{
    public UpdaterState State { get; set; } = new UpdatesInstalled("0.5.0");

    public UpdateCheck Check { get; set; } = new UpToDate("0.5.0");

    public UpdateDownload Download { get; set; } = new UpdateDownloaded("0.6.0");

    public ScriptedUpdater() => Apply = new UpdateApplying();

    public UpdateApply Apply { get; set; }

    public List<string> Asked { get; } = [];

    public Task<UpdateCheck> CheckAsync(CancellationToken cancellationToken)
    {
        lock (Asked)
        {
            Asked.Add("check");
        }

        return Task.FromResult(Check);
    }

    public Task<UpdateDownload> DownloadAsync(UpdateAvailable update, Action<int> progress, CancellationToken cancellationToken)
    {
        lock (Asked)
        {
            Asked.Add($"download {update.Version}");
        }

        progress(50);
        progress(100);
        return Task.FromResult(Download);
    }

    public UpdateApply RestartToApply(UpdateDownloaded update, string[] arguments)
    {
        Asked.Add($"restart {update.Version} [{string.Join(' ', arguments)}]");
        return Apply;
    }

    public UpdateApply ApplyOnExit(UpdateDownloaded update)
    {
        Asked.Add($"on exit {update.Version}");
        return Apply;
    }
}
