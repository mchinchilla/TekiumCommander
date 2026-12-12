namespace Tekium.Commander.Core.Settings;

/// <summary>The toolbar (docs/adr/0033): whether it shows, whether its buttons carry a label, and which buttons.</summary>
internal sealed record ToolbarSettings(bool Visible, bool Labels, ToolbarButtons Buttons)
{
    /// <summary>Every button the app has.</summary>
    public const ToolbarButtons All = ToolbarButtons.Back | ToolbarButtons.Forward | ToolbarButtons.Up | ToolbarButtons.Refresh
        | ToolbarButtons.Copy | ToolbarButtons.Move | ToolbarButtons.NewFolder | ToolbarButtons.Delete
        | ToolbarButtons.Pack | ToolbarButtons.Unpack | ToolbarButtons.TestArchives | ToolbarButtons.Undo
        | ToolbarButtons.Connections | ToolbarButtons.Rename | ToolbarButtons.Search
        | ToolbarButtons.CompareContent;

    /// <summary>Hidden until asked for: shown, it cost about 9 ms of the first frame (docs/adr/0033).</summary>
    public static ToolbarSettings Default { get; } = new(Visible: false, Labels: true, All);
}
