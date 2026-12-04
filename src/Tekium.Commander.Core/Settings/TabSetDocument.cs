namespace Tekium.Commander.Core.Settings;

/// <summary>One panel's tabs as written. Reading goes element by element, so a bad value costs only itself.</summary>
internal sealed class TabSetDocument
{
    /// <summary>Index of the tab shown.</summary>
    public int Current { get; set; }

    public LocationDocument[] Locations { get; set; } = [];
}
