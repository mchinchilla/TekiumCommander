using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Connections;
using Tekium.Commander.App.Localization;
using Tekium.Commander.Core.Connections;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Core.Paths;
using Tekium.Commander.Core.Settings;

namespace Tekium.Commander.App.ViewModels;

/// <summary>
/// The servers in use, and ending them (docs/adr/0055): what the modules say they hold open or are connecting to, and
/// the servers a panel or tab is on, even with no session (a password still to give, a refused one). Disconnecting
/// moves those panels home first, so nothing connects again, then has the module close the session and forget its
/// password. Only while no operation runs: one may be writing to that server.
/// </summary>
internal sealed partial class OpenConnectionsViewModel : ObservableObject
{
    private readonly ModuleCatalog _catalog;
    private readonly PanelTabs[] _sides;
    private readonly OperationsViewModel _operations;
    private readonly SettingsViewModel _settings;
    private readonly Strings _strings;

    public OpenConnectionsViewModel(ModuleCatalog catalog, PanelTabs left, PanelTabs right, OperationsViewModel operations, SettingsViewModel settings, Strings strings)
    {
        _catalog = catalog;
        _sides = [left, right];
        _operations = operations;
        _settings = settings;
        _strings = strings;
        foreach (PanelTabs side in _sides)
        {
            side.Tabs.CollectionChanged += OnTabsChanged;
            foreach (PanelViewModel panel in side.Tabs)
            {
                panel.PropertyChanged += OnPanelChanged;
            }
        }

        // From any thread, and from the module's own: read again on the UI thread.
        catalog.SessionsChanged += (_, _) => Dispatcher.UIThread.Post(Refresh);
        strings.LanguageChanged += (_, _) => Refresh();
        operations.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(OperationsViewModel.IsBusy))
            {
                OnPropertyChanged(nameof(CanDisconnect));
            }
        };
    }

    /// <summary>The list changed: the connections window marks its servers again.</summary>
    public event EventHandler? Changed;

    /// <summary>In address order.</summary>
    public ObservableCollection<OpenConnection> Items { get; } = [];

    [ObservableProperty]
    public partial bool HasAny { get; private set; }

    /// <summary>How many, on the button: a bare number, no phrase to pluralize.</summary>
    [ObservableProperty]
    public partial string CountText { get; private set; } = string.Empty;

    /// <summary>Not while an operation runs: it may be writing to the server.</summary>
    public bool CanDisconnect => !_operations.IsBusy;

    /// <summary>The server in use that <paramref name="location"/> lives on, if it is in use.</summary>
    public OpenConnection? Find(VfsPath location)
    {
        if (VfsPaths.ServerOf(location) is not { } server)
        {
            return null;
        }

        foreach (OpenConnection item in Items)
        {
            if (item.Server == server)
            {
                return item;
            }
        }

        return null;
    }

    /// <summary>Reads what is in use again. On the UI thread.</summary>
    public void Refresh()
    {
        var found = new Dictionary<RemoteServer, bool>();
        foreach (RegisteredRemoteSessions registered in _catalog.RemoteSessions)
        {
            IRemoteSessions sessions = registered.Sessions;
            string scheme = sessions.Scheme;
            foreach (RemoteSession session in sessions.Open)
            {
                var server = new RemoteServer(scheme, session.Authority);
                found[server] = (found.TryGetValue(server, out bool connected) && connected) || session.IsConnected;
            }
        }

        foreach (PanelTabs side in _sides)
        {
            foreach (PanelViewModel panel in side.Tabs)
            {
                if (VfsPaths.ServerOf(panel.Path) is { } server)
                {
                    found.TryAdd(server, false);
                }
            }
        }

        var items = new List<OpenConnection>(found.Count);
        foreach ((RemoteServer server, bool connected) in found)
        {
            bool session = connected || IsConnecting(server);
            string state = connected ? _strings.OpenConnectionsConnected
                : session ? _strings.OpenConnectionsConnecting
                : _strings.OpenConnectionsIdle;
            items.Add(new OpenConnection(server, SavedName(server) ?? string.Empty, state, connected));
        }

        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].Title.Length == 0)
            {
                items[i] = items[i] with { Title = items[i].Address };
            }
        }

        items.Sort((a, b) => string.CompareOrdinal(a.Address, b.Address));
        if (items.SequenceEqual(Items))
        {
            return;
        }

        Items.Clear();
        foreach (OpenConnection item in items)
        {
            Items.Add(item);
        }

        HasAny = Items.Count > 0;
        CountText = Items.Count.ToString(CultureInfo.CurrentCulture);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The flyout's button, or the connections window's.</summary>
    [RelayCommand]
    public Task DisconnectAsync(OpenConnection? item) => item is null ? Task.CompletedTask : DisconnectAsync(item.Server);

    /// <summary>
    /// Panels and tabs on <paramref name="server"/> go home, then the module ends the session (docs/adr/0055). In this
    /// order: a panel still there would connect again on its next listing, and ask for the password again.
    /// </summary>
    public async Task DisconnectAsync(RemoteServer server)
    {
        ArgumentNullException.ThrowIfNull(server);
        if (!CanDisconnect)
        {
            return;
        }

        foreach (PanelTabs side in _sides)
        {
            foreach (PanelViewModel panel in side.Tabs.ToArray())
            {
                if (VfsPaths.ServerOf(panel.Path) == server)
                {
                    await panel.LeaveServerAsync();
                }
            }
        }

        if (_catalog.TryGetRemoteSessions(server.Scheme, out IRemoteSessions? sessions))
        {
            VfsAuthority authority = server.Authority;
            await Task.Run(() => sessions.DisconnectAsync(authority, CancellationToken.None).AsTask());
        }

        Refresh();
    }

    private bool IsConnecting(RemoteServer server)
    {
        if (!_catalog.TryGetRemoteSessions(server.Scheme, out IRemoteSessions? sessions))
        {
            return false;
        }

        foreach (RemoteSession session in sessions.Open)
        {
            if (session.Authority == server.Authority)
            {
                return true;
            }
        }

        return false;
    }

    private string? SavedName(RemoteServer server)
    {
        foreach (SavedConnection saved in _settings.Connections)
        {
            if (VfsPaths.ServerOf(saved.Location) == server)
            {
                return saved.Name;
            }
        }

        return null;
    }

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (PanelViewModel panel in e.OldItems?.OfType<PanelViewModel>() ?? [])
        {
            panel.PropertyChanged -= OnPanelChanged;
        }

        foreach (PanelViewModel panel in e.NewItems?.OfType<PanelViewModel>() ?? [])
        {
            panel.PropertyChanged += OnPanelChanged;
        }

        Refresh();
    }

    private void OnPanelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PanelViewModel.Path))
        {
            Refresh();
        }
    }
}
