namespace Tekium.Commander.Core.Settings;

/// <summary>
/// A location as data (docs/adr/0041), not as shown text: reading shown text back needs the modules that know which
/// names are archives, and at startup none is loaded yet. Written only; reading goes element by element.
/// </summary>
internal sealed class LocationDocument
{
    public string? Scheme { get; set; }

    public string? Path { get; set; }

    /// <summary>The server's user, host and port, when the file system has one.</summary>
    public string? User { get; set; }

    public string? Host { get; set; }

    public int? Port { get; set; }

    /// <summary>The archive file this location is inside of.</summary>
    public LocationDocument? Archive { get; set; }
}
