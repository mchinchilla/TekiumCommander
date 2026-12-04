namespace Tekium.Commander.App.Viewing;

/// <summary>What every open viewer shares: closing it, and which modules it still holds objects of (docs/adr/0035 §7).</summary>
internal interface IOpenViewer
{
    /// <summary>Done once the viewer has let go of everything it held.</summary>
    Task Closed { get; }

    /// <summary>Whether unloading <paramref name="moduleId"/> must close this viewer first.</summary>
    bool DependsOn(string moduleId);

    /// <summary>Asks the window to close; the window then calls <see cref="CloseAsync"/>.</summary>
    void RequestClose();

    /// <summary>Stops reading and lets go of the plugin's objects. Idempotent.</summary>
    Task CloseAsync();
}
