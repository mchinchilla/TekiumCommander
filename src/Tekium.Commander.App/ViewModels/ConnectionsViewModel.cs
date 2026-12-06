using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tekium.Commander.Abstractions;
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

    public ConnectionsViewModel(Strings strings, SettingsViewModel settings, ModuleCatalog catalog, string defaultUser)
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
    }

    /// <summary>Connect was chosen with a valid form: the window closes and the active panel goes there.</summary>
    public event EventHandler<VfsPath>? ConnectRequested;

    public Strings Strings { get; }

    /// <summary>The servers saved, in the user's order.</summary>
    public ObservableCollection<ConnectionItem> Saved { get; } = [];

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

    /// <summary>Picking a saved server puts it in the form, to connect, change or delete.</summary>
    partial void OnSelectedChanged(ConnectionItem? value)
    {
        if (value is null)
        {
            return;
        }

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
    }

    /// <summary>Clears the form for another server.</summary>
    [RelayCommand]
    public void New()
    {
        Selected = null;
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
        ConnectionAddressResult result = ConnectionAddress.Build(new ConnectionFields(Scheme, Host, Port, User, Folder), _defaultUser, _catalog);
        switch (result)
        {
            case ConnectionBuilt built:
                Problem = null;
                return built.Location;
            case ConnectionInvalid invalid:
                Problem = invalid.Problem switch
                {
                    ConnectionProblem.NoHost => Strings.ConnectionsProblemHost,
                    ConnectionProblem.BadHost => Strings.ConnectionsProblemBadHost,
                    ConnectionProblem.BadPort => Strings.ConnectionsProblemPort,
                    ConnectionProblem.BadUser => Strings.ConnectionsProblemUser,
                    ConnectionProblem.UnknownScheme => Strings.ConnectionsProblemScheme,
                    _ => throw new ArgumentOutOfRangeException(nameof(result), invalid.Problem, "Not a connection problem."),
                };
                return null;
            case null:
                throw new InvalidOperationException("The form was read to nothing.");
        }
    }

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
