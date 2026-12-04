using System.ComponentModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Updates;
using Tekium.Commander.Core.Updates;

namespace Tekium.Commander.App.ViewModels;

/// <summary>
/// The app updating itself (docs/adr/0032). After the first frame it looks at most once a day, if the user leaves it
/// on and this copy can update; a newer version downloads quietly and a strip offers to restart. Closing the app
/// installs it too. Nothing reaches the network when there is no feed, the copy was not installed, or it is off.
/// </summary>
internal sealed partial class UpdatesViewModel : ObservableObject
{
    private readonly IAppUpdater _updater;
    private readonly SettingsViewModel _settings;
    private readonly OperationsViewModel _operations;
    private readonly UpdateCheckLog? _log;
    private readonly TimeProvider _time;
    private Func<Strings, string> _status;
    private UpdateDownloaded? _downloaded;
    private int _running;

    /// <param name="strings">Texts.</param>
    /// <param name="updater">The package's updater.</param>
    /// <param name="settings">Whether automatic checks are on.</param>
    /// <param name="operations">A restart waits for the running operation.</param>
    /// <param name="log">When the last check was; none checks on every start (tests).</param>
    /// <param name="time">Now.</param>
    public UpdatesViewModel(Strings strings, IAppUpdater updater, SettingsViewModel settings, OperationsViewModel operations, UpdateCheckLog? log, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(operations);
        Strings = strings;
        _updater = updater;
        _settings = settings;
        _operations = operations;
        _log = log;
        _time = time;
        _status = _ => string.Empty;
        strings.LanguageChanged += OnLanguageChanged;
        operations.PropertyChanged += OnOperationsChanged;
    }

    public Strings Strings { get; }

    /// <summary>The last thing that happened, for Settings; empty until something does.</summary>
    public string Status => _status(Strings);

    /// <summary>Looking or downloading now.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckNowCommand))]
    public partial bool IsBusy { get; private set; }

    /// <summary>A new version is downloaded and waits to be installed: the main window shows its strip.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestartCommand))]
    public partial bool IsReady { get; private set; }

    /// <summary>The strip's text.</summary>
    public string ReadyText => _downloaded is { } ready ? Strings.UpdatesReady(ready.Version) : string.Empty;

    /// <summary>Why Restart is greyed, or nothing.</summary>
    public string? RestartTip => _operations.IsBusy ? Strings.UpdatesRestartBusy : null;

    /// <summary>The Settings check box; saved at once.</summary>
    public bool CheckAutomatically
    {
        get => _settings.CheckForUpdates;
        set
        {
            if (value != _settings.CheckForUpdates)
            {
                _settings.ChooseCheckForUpdates(value);
                OnPropertyChanged();
            }
        }
    }

    /// <summary>What the app is started with after a restart: where the left panel was, by default nothing.</summary>
    public Func<string[]> RestartArguments { get; set; } = static () => [];

    /// <summary>Runs just before the app restarts to apply an update: what the window keeps on closing (docs/adr/0041).</summary>
    public Action BeforeRestart { get; set; } = static () => { };

    /// <summary>The once-a-day check after the first frame; everything off the UI thread until results come back.</summary>
    public async Task StartAutomaticAsync(CancellationToken cancellationToken)
    {
        if (!_settings.CheckForUpdates)
        {
            return;
        }

        // The first look at the package's state reads the disk: not on the UI thread.
        UpdaterState state = await Task.Run(() => _updater.State, cancellationToken).ConfigureAwait(true);
        if (state.Value is not UpdatesInstalled || !UpdateSchedule.IsDue(LastCheck(), _time.GetUtcNow()))
        {
            return;
        }

        await RunAsync(cancellationToken).ConfigureAwait(true);
    }

    /// <summary>Called as the app ends: a downloaded version is installed once it has.</summary>
    public void ApplyOnExit()
    {
        if (_downloaded is { } ready && _updater.ApplyOnExit(ready).Value is UpdateFailed failed)
        {
            Trace.TraceWarning("updates: not installed on exit: {0}", failed.Reason);
        }
    }

    private bool CanCheckNow() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanCheckNow))]
    private Task CheckNowAsync() => RunAsync(CancellationToken.None);

    private bool CanRestart() => IsReady && !_operations.IsBusy;

    [RelayCommand(CanExecute = nameof(CanRestart))]
    private void Restart()
    {
        if (_downloaded is not { } ready)
        {
            return;
        }

        BeforeRestart();
        // Returns only when the installer did not take over.
        if (_updater.RestartToApply(ready, RestartArguments()).Value is UpdateFailed failed)
        {
            Show(s => s.UpdatesStatusNotApplied(failed.Reason));
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _running, 1) == 1)
        {
            return;
        }

        IsBusy = true;
        try
        {
            if (_downloaded is { } ready)
            {
                Show(s => s.UpdatesStatusReady(ready.Version));
                return;
            }

            Show(static s => s.UpdatesStatusChecking);
            UpdateCheck check = await Task.Run(() => _updater.CheckAsync(cancellationToken), cancellationToken).ConfigureAwait(true);
            UpdateAvailable? available = Found(check);
            if (available is { } update)
            {
                await DownloadAsync(update, cancellationToken).ConfigureAwait(true);
            }
        }
        finally
        {
            IsBusy = false;
            Volatile.Write(ref _running, 0);
        }
    }

    /// <summary>Shows what the check found; a newer version is returned to be downloaded.</summary>
    private UpdateAvailable? Found(UpdateCheck check)
    {
#pragma warning disable CA1508 // Its flow analysis predates unions: every arm is reachable.
        return check switch
        {
            UpdatesNoFeed => Shown(static s => s.UpdatesStatusNoFeed),
            UpdatesNotInstalled => Shown(static s => s.UpdatesStatusNotInstalled),
            UpToDate current => Checked(s => s.UpdatesStatusUpToDate(current.CurrentVersion)),
            // Recorded only once it is downloaded: a download that fails is tried again on the next start.
            UpdateAvailable update => update,
            UpdateFailed failed => Shown(s => s.UpdatesStatusFailed(failed.Reason)),
            UpdateCancelled => null,
            null => throw new InvalidOperationException("The updater returned no result."),
        };
#pragma warning restore CA1508
    }

    private async Task DownloadAsync(UpdateAvailable update, CancellationToken cancellationToken)
    {
        int shown = -1;
        void Progress(int percent)
        {
            if (Interlocked.Exchange(ref shown, percent) != percent)
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() => Show(s => s.UpdatesStatusDownloading(update.Version, percent)));
            }
        }

        Show(s => s.UpdatesStatusDownloading(update.Version, 0));
        UpdateDownload download = await Task.Run(() => _updater.DownloadAsync(update, Progress, cancellationToken), cancellationToken).ConfigureAwait(true);
#pragma warning disable CA1508 // Its flow analysis predates unions: every arm is reachable.
        _ = download switch
        {
            UpdateDownloaded ready => Ready(ready),
            UpdateFailed failed => Shown(s => s.UpdatesStatusFailed(failed.Reason)),
            UpdateCancelled => null,
            null => throw new InvalidOperationException("The updater returned no result."),
        };
#pragma warning restore CA1508
    }

    private UpdateAvailable? Ready(UpdateDownloaded ready)
    {
        Record();
        _downloaded = ready;
        Show(s => s.UpdatesStatusReady(ready.Version));
        IsReady = true;
        OnPropertyChanged(nameof(ReadyText));
        return null;
    }

    /// <summary>The feed said there is nothing newer: today's check is done.</summary>
    private UpdateAvailable? Checked(Func<Strings, string> status)
    {
        Record();
        Show(status);
        return null;
    }

    /// <summary>When the last check was; an unreadable record means never, so the check is due: the safe side.</summary>
    private DateTimeOffset? LastCheck()
    {
#pragma warning disable CA1508 // Its flow analysis predates unions: every arm is reachable.
        return _log?.Read() switch
        {
            null => null,
            LastChecked last => last.Time,
            NeverChecked => null,
            LastCheckUnreadable unreadable => Logged(unreadable.Reason),
        };
#pragma warning restore CA1508

        DateTimeOffset? Logged(string reason)
        {
            Trace.TraceWarning("updates: {0} unreadable: {1}", _log.Path, reason);
            return null;
        }
    }

    private void Record()
    {
        if (_log?.Record(_time.GetUtcNow()).Value is LastCheckNotRecorded failed)
        {
            Trace.TraceWarning("updates: {0} not written: {1}", _log.Path, failed.Reason);
        }
    }

    private UpdateAvailable? Shown(Func<Strings, string> status)
    {
        Show(status);
        return null;
    }

    private void Show(Func<Strings, string> status)
    {
        _status = status;
        OnPropertyChanged(nameof(Status));
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(ReadyText));
        OnPropertyChanged(nameof(RestartTip));
    }

    private void OnOperationsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OperationsViewModel.IsBusy))
        {
            RestartCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(RestartTip));
        }
    }
}
