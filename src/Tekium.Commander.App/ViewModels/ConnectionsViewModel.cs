using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Connections;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.Localization;
using Tekium.Commander.Core.Connections;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Core.Settings;

namespace Tekium.Commander.App.ViewModels;

/// <summary>
/// The connections window (docs/adr/0052): the servers the user saved, and a form to connect to one, save it or edit
/// it. Nothing here knows SFTP: the protocols are the remote schemes the loaded modules registered, asked when the
/// window opens because plugins load after the first frame. Passwords have no field: they are asked when connecting.
/// </summary>
internal sealed partial class ConnectionsViewModel : ObservableObject
{
    private readonly SettingsViewModel _settings;
    private readonly ModuleCatalog _catalog;
    private readonly string _defaultUser;
    private readonly OpenConnectionsViewModel? _open;

    /// <summary>Offered servers shown, at most.</summary>
    private const int MaxOffered = 512;

    /// <param name="strings">The window's words.</param>
    /// <param name="settings">Where the saved servers are kept.</param>
    /// <param name="catalog">The loaded modules: the protocols and the servers they offer.</param>
    /// <param name="defaultUser">The local user, for an empty user field.</param>
    /// <param name="open">The servers in use, to mark and disconnect (docs/adr/0055); null shows none.</param>
    public ConnectionsViewModel(Strings strings, SettingsViewModel settings, ModuleCatalog catalog, string defaultUser, OpenConnectionsViewModel? open = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Strings = strings;
        _settings = settings;
        _catalog = catalog;
        _defaultUser = defaultUser;
        Schemes = catalog.RemoteSchemes;
        Scheme = Schemes.Count > 0 ? Schemes[0] : string.Empty;
        foreach (SavedConnection connection in settings.Connections)
        {
            Saved.Add(new ConnectionItem(connection.Name, connection.Location));
        }

        _open = open;
        if (open is not null)
        {
            open.Changed += OnOpenChanged;
            open.PropertyChanged += OnOpenPropertyChanged;
            open.Refresh();   // a connection that died quietly says nothing: asked again now
            Mark();
        }
    }

    /// <summary>The window closed: it stops following the servers in use.</summary>
    public void Detach()
    {
        if (_open is not null)
        {
            _open.Changed -= OnOpenChanged;
            _open.PropertyChanged -= OnOpenPropertyChanged;
        }
    }

    /// <summary>The selected server is in use and can be disconnected now.</summary>
    public bool CanDisconnect => _open is { CanDisconnect: true } && (Selected ?? SelectedOffered) is { IsInUse: true };

    /// <summary>Ends the selected server's session, moving off it the panels on it (docs/adr/0055).</summary>
    [RelayCommand]
    public Task Disconnect() =>
        _open is not null && (Selected ?? SelectedOffered) is { IsInUse: true } item && Core.Paths.VfsPaths.ServerOf(item.Location) is { } server
            ? _open.DisconnectAsync(server)
            : Task.CompletedTask;

    private void OnOpenChanged(object? sender, EventArgs e) => Mark();

    private void OnOpenPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OpenConnectionsViewModel.CanDisconnect))
        {
            OnPropertyChanged(nameof(CanDisconnect));
        }
    }

    /// <summary>Each listed server says whether it is in use.</summary>
    private void Mark()
    {
        if (_open is null)
        {
            return;
        }

        foreach (ObservableCollection<ConnectionItem> list in (ReadOnlySpan<ObservableCollection<ConnectionItem>>)[Saved, Offered])
        {
            foreach (ConnectionItem item in list)
            {
                item.State = _open.Find(item.Location)?.State;
            }
        }

        OnPropertyChanged(nameof(CanDisconnect));
    }

    /// <summary>Connect was chosen with a valid form: the window closes and the active panel goes there.</summary>
    public event EventHandler<VfsPath>? ConnectRequested;

    public Strings Strings { get; }

    /// <summary>The servers saved, in the user's order.</summary>
    public ObservableCollection<ConnectionItem> Saved { get; } = [];

    /// <summary>The servers the loaded modules offer (the hosts of ~/.ssh/config), copied: nothing of a module is kept.</summary>
    public ObservableCollection<ConnectionItem> Offered { get; } = [];

    /// <summary>The heading over <see cref="Offered"/>: where they come from.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOfferedHeading))]
    public partial string? OfferedHeading { get; private set; }

    public bool HasOfferedHeading => OfferedHeading is not null;

    /// <summary>Sources that could not be read, said in words; null when every one was.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOfferedProblem))]
    public partial string? OfferedProblem { get; private set; }

    public bool HasOfferedProblem => OfferedProblem is not null;

    /// <summary>The remote file systems loaded now; empty when none is.</summary>
    public IReadOnlyList<string> Schemes { get; }

    /// <summary>Whether there is anything to connect to.</summary>
    public bool CanConnect => Schemes.Count > 0;

    /// <summary>The protocol list shows only when there is a choice.</summary>
    public bool HasSeveralSchemes => Schemes.Count > 1;

    /// <summary>What an empty user field means: the local user's name, as in a typed address.</summary>
    public string UserHint => _defaultUser;

    /// <summary>What an empty folder means: the server's root. A path, never translated (invariant 11).</summary>
    public string FolderHint { get; } = "/";

    /// <summary>What an empty port field means: the protocol's own.</summary>
    public string PortHint => _catalog.TryGetDefaultPort(Scheme, out int port) ? port.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;

    [ObservableProperty]
    public partial ConnectionItem? Selected { get; set; }

    /// <summary>An offered server picked: it fills the form to connect, or to save as the user's own.</summary>
    [ObservableProperty]
    public partial ConnectionItem? SelectedOffered { get; set; }

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PortHint))]
    public partial string Scheme { get; set; }

    [ObservableProperty]
    public partial string Host { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Port { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string User { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Folder { get; set; } = string.Empty;

    /// <summary>Why the last Connect or Save was refused, already translated; null when nothing is wrong.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string? Problem { get; private set; }

    public bool HasProblem => Problem is not null;

    /// <summary>
    /// Asks every module's source, off the UI thread, and copies what each lists into the window's own items. Only
    /// locations on a remote scheme loaded now are kept: what the module says is data, checked like a typed address.
    /// </summary>
    public async Task LoadOfferedAsync(CancellationToken cancellationToken)
    {
        var origins = new List<string>();
        var unreadable = new List<string>();
        foreach (RegisteredConnectionSource registered in _catalog.ConnectionSources)
        {
            IConnectionSource source = registered.Source;
            string origin = source.Origin;
            ConnectionListResult result = await Task.Run(() => source.ListAsync(cancellationToken).AsTask(), cancellationToken);
            switch (result)
            {
                case ConnectionsListed listed:
                    origins.Add(origin);
                    foreach (OfferedConnection offered in listed.Connections)
                    {
                        if (Offered.Count < MaxOffered && ConnectionsCodec.Named(offered.Name) is { } name
                            && offered.Location is { Authority: not null, Container: null } location
                            && _catalog.TryGetDefaultPort(location.Scheme, out _))
                        {
                            Offered.Add(new ConnectionItem(name, location));
                        }
                    }

                    break;
                case ConnectionsUnreadable:
                    unreadable.Add(Strings.ConnectionsUnreadable(origin));
                    break;
                case Cancelled:
                    return;
                case null:
                    throw new InvalidOperationException("A connection source answered nothing.");
            }
        }

        Mark();
        OfferedHeading = Offered.Count > 0 ? Strings.ConnectionsFrom(string.Join(", ", origins)) : null;
        OfferedProblem = unreadable.Count > 0 ? string.Join(" ", unreadable) : null;
    }

    /// <summary>Picking a saved server puts it in the form, to connect, change or delete.</summary>
    partial void OnSelectedChanged(ConnectionItem? value)
    {
        OnPropertyChanged(nameof(CanDisconnect));
        if (value is null)
        {
            return;
        }

        SelectedOffered = null;
        Fill(value);
    }

    /// <summary>Picking an offered server puts it in the form; Save then keeps it as a new one of the user's.</summary>
    partial void OnSelectedOfferedChanged(ConnectionItem? value)
    {
        OnPropertyChanged(nameof(CanDisconnect));
        if (value is null)
        {
            return;
        }

        Selected = null;
        Fill(value);
    }

    private void Fill(ConnectionItem value)
    {
        ConnectionFields fields = ConnectionAddress.FieldsOf(value.Location);
        Name = value.Name;
        Scheme = fields.Scheme;
        Host = fields.Host;
        Port = _catalog.TryGetDefaultPort(fields.Scheme, out int port) && fields.Port == port.ToString(System.Globalization.CultureInfo.InvariantCulture) ? string.Empty : fields.Port;
        User = fields.User == _defaultUser ? string.Empty : fields.User;
        Folder = fields.Folder;
        Problem = null;
    }

    /// <summary>Opens the form's server in the active panel.</summary>
    [RelayCommand]
    public void Connect()
    {
        if (Built() is { } location)
        {
            ConnectRequested?.Invoke(this, location);
        }
    }

    /// <summary>Opens a saved server as it is (a double click in the list).</summary>
    public void Connect(ConnectionItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        ConnectRequested?.Invoke(this, item.Location);
    }

    /// <summary>Saves the form: over the selected server, or as a new one at the end.</summary>
    [RelayCommand]
    public void Save()
    {
        if (ConnectionsCodec.Named(Name) is not { } name)
        {
            Problem = Strings.ConnectionsProblemName;
            return;
        }

        if (Built() is not { } location)
        {
            return;
        }

        var item = new ConnectionItem(name, location);
        int index = Selected is { } selected ? Saved.IndexOf(selected) : -1;
        if (index >= 0)
        {
            Saved[index] = item;
        }
        else
        {
            Saved.Add(item);
        }

        Selected = item;
        Persist();
        Mark();
    }

    /// <summary>Clears the form for another server.</summary>
    [RelayCommand]
    public void New()
    {
        Selected = null;
        SelectedOffered = null;
        Name = Host = Port = User = Folder = string.Empty;
        Problem = null;
    }

    /// <summary>Removes the selected server.</summary>
    [RelayCommand]
    public void Delete()
    {
        if (Selected is { } selected && Saved.Remove(selected))
        {
            Persist();
            New();
        }
    }

    private VfsPath? Built()
    {
        // A switch expression, not a statement: see SshConfigSource.ListAsync (invalid IL in Release otherwise).
        ConnectionAddressResult result = ConnectionAddress.Build(new ConnectionFields(Scheme, Host, Port, User, Folder), _defaultUser, _catalog);
        (VfsPath? location, string? problem) = result switch
        {
            ConnectionBuilt built => (built.Location, (string?)null),
            ConnectionInvalid invalid => ((VfsPath?)null, ProblemText(invalid.Problem)),
        };
        Problem = problem;
        return location;
    }

    private string ProblemText(ConnectionProblem problem) => problem switch
    {
        ConnectionProblem.NoHost => Strings.ConnectionsProblemHost,
        ConnectionProblem.BadHost => Strings.ConnectionsProblemBadHost,
        ConnectionProblem.BadPort => Strings.ConnectionsProblemPort,
        ConnectionProblem.BadUser => Strings.ConnectionsProblemUser,
        ConnectionProblem.UnknownScheme => Strings.ConnectionsProblemScheme,
        _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, "Not a connection problem."),
    };

    private void Persist()
    {
        var connections = new SavedConnection[Saved.Count];
        for (int i = 0; i < connections.Length; i++)
        {
            connections[i] = new SavedConnection(Saved[i].Name, Saved[i].Location);
        }

        _settings.ChooseConnections(connections);
    }
}
