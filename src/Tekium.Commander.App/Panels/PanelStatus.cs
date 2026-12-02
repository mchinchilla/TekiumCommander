namespace Tekium.Commander.App.Panels;

/// <summary>What the panel is showing. Drives visuals only; no text until the catalog arrives in M2.</summary>
internal enum PanelStatus
{
    /// <summary>Listing in progress.</summary>
    Loading = 0,

    /// <summary>Complete listing.</summary>
    Ready = 1,

    /// <summary>Some entries were read before an error.</summary>
    Partial = 2,

    /// <summary>Nothing could be listed.</summary>
    Error = 3,
}
