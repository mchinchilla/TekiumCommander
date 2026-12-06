namespace Tekium.Commander.Core.Settings;

/// <summary>One entry of the "connections" array as written (docs/adr/0052). Reading goes element by element.</summary>
internal sealed class ConnectionDocument
{
    public string? Name { get; set; }

    public LocationDocument? Location { get; set; }
}
