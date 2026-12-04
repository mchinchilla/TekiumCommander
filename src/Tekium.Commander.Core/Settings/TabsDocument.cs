namespace Tekium.Commander.Core.Settings;

/// <summary>The "tabs" object of settings.json as written (docs/adr/0041): each panel's tabs, or nothing for that side.</summary>
internal sealed class TabsDocument
{
    public TabSetDocument? Left { get; set; }

    public TabSetDocument? Right { get; set; }
}
