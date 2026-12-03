using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.Tests.Operations;
using Tekium.Commander.App.Updates;
using Avalonia.Controls;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Views;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Core.Settings;
using Tekium.Commander.Operations;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.App.Tests.Updates;

/// <summary>
/// The app updating itself (docs/adr/0032): when it looks, what it shows, and that a restart never cuts an operation
/// short. The updater is scripted; the real one is checked end to end in a container.
/// </summary>
public sealed class UpdatesViewModelTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    private readonly ScriptedUpdater _updater = new();
    private readonly MemoryFileSystem _fs = new();
    private readonly PanelViewModel _left;
    private readonly PanelViewModel _right;
    private readonly OperationQueue _queue;
    private readonly OperationsViewModel _operations;
    private readonly ScriptedPrompts _prompts = new();
    private readonly Strings _strings;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "tekium-updates-" + Guid.NewGuid().ToString("N"));
    private readonly UpdateCheckLog _log;

    public UpdatesViewModelTests()
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new MemoryModule(_fs));
        RowFormat format = Formats.Invariant();
        _strings = format.Strings;
        _left = new PanelViewModel(catalog, format);
        _right = new PanelViewModel(catalog, format);
        _queue = new OperationQueue(catalog, TimeProvider.System);
        _operations = new OperationsViewModel(_queue, catalog, format.Strings) { Prompts = _prompts };
        _log = new UpdateCheckLog(Path.Combine(_folder, "last-update-check"));
    }

    [Fact]
    public Task TurnedOffNothingIsAsked() => UiThread.Run(async () =>
    {
        UpdatesViewModel updates = Create(AppSettings.Default with { CheckForUpdates = false });

        await updates.StartAutomaticAsync(CancellationToken.None);

        Assert.Empty(_updater.Asked);
        Assert.False(File.Exists(_log.Path));
    });

    [Fact]
    public Task WithoutAFeedOrAnInstalledCopyNothingIsAskedNorWritten() => UiThread.Run(async () =>
    {
        foreach (UpdaterState state in (UpdaterState[])[new UpdatesNoFeed(), new UpdatesNotInstalled()])
        {
            _updater.State = state;
            await Create().StartAutomaticAsync(CancellationToken.None);
        }

        Assert.Empty(_updater.Asked);
        Assert.False(File.Exists(_log.Path));
    });

    [Fact]
    public Task AtMostOnceADay() => UiThread.Run(async () =>
    {
        var time = new FixedTime(Now);
        await Create(time: time).StartAutomaticAsync(CancellationToken.None);
        time.Now = Now.AddHours(23);
        await Create(time: time).StartAutomaticAsync(CancellationToken.None);
        time.Now = Now.AddHours(24);
        await Create(time: time).StartAutomaticAsync(CancellationToken.None);

        Assert.Equal(["check", "check"], _updater.Asked);
    });

    [Fact]
    public Task UpToDateSaysWhichVersionRuns() => UiThread.Run(async () =>
    {
        UpdatesViewModel updates = Create();

        await updates.StartAutomaticAsync(CancellationToken.None);

        Assert.Equal(_strings.UpdatesStatusUpToDate("0.5.0"), updates.Status);
        Assert.False(updates.IsReady);
        Assert.Equal(new LastChecked(Now), _log.Read().Value);
    });

    [Fact]
    public Task AFailedCheckIsShownAndTriedAgainNextStart() => UiThread.Run(async () =>
    {
        _updater.Check = new UpdateFailed("No such host is known.");
        UpdatesViewModel updates = Create();

        await updates.StartAutomaticAsync(CancellationToken.None);

        Assert.Equal(_strings.UpdatesStatusFailed("No such host is known."), updates.Status);
        Assert.IsType<NeverChecked>(_log.Read().Value);
        Assert.False(updates.IsReady);
    });

    [Fact]
    public Task ANewerVersionDownloadsAndOffersARestart() => UiThread.Run(async () =>
    {
        _updater.Check = new UpdateAvailable("0.6.0", 70_000_000);
        UpdatesViewModel updates = Create();

        await updates.StartAutomaticAsync(CancellationToken.None);

        Assert.Equal(["check", "download 0.6.0"], _updater.Asked);
        Assert.True(updates.IsReady);
        Assert.Equal(_strings.UpdatesReady("0.6.0"), updates.ReadyText);
        Assert.Equal(_strings.UpdatesStatusReady("0.6.0"), updates.Status);
        Assert.True(updates.RestartCommand.CanExecute(null));

        updates.RestartArguments = () => ["/home/u"];
        updates.RestartCommand.Execute(null);

        Assert.Equal("restart 0.6.0 [/home/u]", _updater.Asked[^1]);
    });

    [Fact]
    public Task AFailedDownloadOffersNothing() => UiThread.Run(async () =>
    {
        _updater.Check = new UpdateAvailable("0.6.0", 70_000_000);
        _updater.Download = new UpdateFailed("Checksum failed.");
        UpdatesViewModel updates = Create();

        await updates.StartAutomaticAsync(CancellationToken.None);

        Assert.False(updates.IsReady);
        Assert.Equal(_strings.UpdatesStatusFailed("Checksum failed."), updates.Status);
        Assert.IsType<NeverChecked>(_log.Read().Value);   // tried again on the next start
        updates.ApplyOnExit();
        Assert.DoesNotContain(_updater.Asked, a => a.StartsWith("on exit", StringComparison.Ordinal));
    });

    [Fact]
    public Task ClosingInstallsWhatWasDownloadedAndOnlyThat() => UiThread.Run(async () =>
    {
        UpdatesViewModel nothing = Create();
        await nothing.StartAutomaticAsync(CancellationToken.None);
        nothing.ApplyOnExit();
        Assert.Equal(["check"], _updater.Asked);

        _updater.Check = new UpdateAvailable("0.6.0", 1);
        UpdatesViewModel ready = Create(time: new FixedTime(Now.AddDays(2)));
        await ready.StartAutomaticAsync(CancellationToken.None);
        ready.ApplyOnExit();

        Assert.Equal("on exit 0.6.0", _updater.Asked[^1]);
    });

    [Fact]
    public Task AnInstallerThatDoesNotStartIsShown() => UiThread.Run(async () =>
    {
        _updater.Check = new UpdateAvailable("0.6.0", 1);
        _updater.Apply = new UpdateFailed("Update.exe not found.");
        UpdatesViewModel updates = Create();
        await updates.StartAutomaticAsync(CancellationToken.None);

        updates.RestartCommand.Execute(null);

        Assert.Equal(_strings.UpdatesStatusNotApplied("Update.exe not found."), updates.Status);
    });

    [Fact]
    public Task CheckNowLooksEvenWhenTheAutomaticCheckIsOffOrNotDue() => UiThread.Run(async () =>
    {
        _log.Record(Now);
        UpdatesViewModel updates = Create(AppSettings.Default with { CheckForUpdates = false });

        await updates.CheckNowCommand.ExecuteAsync(null);

        Assert.Equal(["check"], _updater.Asked);
    });

    [Fact]
    public Task TheCheckBoxIsSaved() => UiThread.Run(() =>
    {
        var settings = new SettingsViewModel(_strings, null, AppSettings.Default);
        UpdatesViewModel updates = Create(settings: settings);

        updates.CheckAutomatically = false;

        Assert.False(settings.CheckForUpdates);
        return Task.CompletedTask;
    });

    [Fact]
    public Task RestartWaitsForTheRunningOperation() => UiThread.Run(async () =>
    {
        _updater.Check = new UpdateAvailable("0.6.0", 1);
        UpdatesViewModel updates = Create();
        await updates.StartAutomaticAsync(CancellationToken.None);
        _fs.AddDirectory("/src");
        _fs.AddDirectory("/dst");
        _fs.AddFile("/src/a.txt", "a");
        await _left.LoadAsync(_fs.Path("/src"));
        await _left.Completed;
        await _right.LoadAsync(_fs.Path("/dst"));
        await _right.Completed;
        _left.SelectedIndex = 1;
        _prompts.Targets.Enqueue("/dst");
        using var reading = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        _fs.BeforeCall = call =>
        {
            if (call.StartsWith("open /src/a.txt", StringComparison.Ordinal))
            {
                reading.Set();
                release.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            }
        };

        Task copy = _operations.CopyAsync(_left, _right);
        await WindowHarness.Until(() => reading.IsSet);

        Assert.False(updates.RestartCommand.CanExecute(null));
        Assert.Equal(_strings.UpdatesRestartBusy, updates.RestartTip);

        release.Set();
        await copy;
        Assert.True(updates.RestartCommand.CanExecute(null));
        Assert.Null(updates.RestartTip);
    });

    [Fact]
    public Task SettingsShowsTheUpdatesOnlyWhenTheAppHasThem() => UiThread.Run(async () =>
    {
        var settings = new SettingsViewModel(_strings, null, AppSettings.Default);
        var without = new SettingsWindow(settings);
        without.Show();
        Assert.False(without.FindControl<StackPanel>("UpdatesPanel")!.IsVisible);
        without.Close();

        UpdatesViewModel updates = Create(settings);
        var with = new SettingsWindow(settings, updates);
        with.Show();
        CheckBox box = with.FindControl<CheckBox>("UpdatesCheckBox")!;
        Assert.True(with.FindControl<StackPanel>("UpdatesPanel")!.IsVisible);
        Assert.True(box.IsChecked);

        box.IsChecked = false;
        await updates.CheckNowCommand.ExecuteAsync(null);

        Assert.False(settings.CheckForUpdates);
        Assert.Equal(_strings.UpdatesStatusUpToDate("0.5.0"), with.FindControl<TextBlock>("UpdatesStatus")!.Text);
        with.Close();
    });

    public void Dispose()
    {
        _left.Dispose();
        _right.Dispose();
        _queue.Dispose();
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private UpdatesViewModel Create(AppSettings? settings = null, TimeProvider? time = null) =>
        Create(new SettingsViewModel(_strings, null, settings ?? AppSettings.Default), time);

    private UpdatesViewModel Create(SettingsViewModel settings, TimeProvider? time = null) =>
        new(_strings, _updater, settings, _operations, _log, time ?? new FixedTime(Now));

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
