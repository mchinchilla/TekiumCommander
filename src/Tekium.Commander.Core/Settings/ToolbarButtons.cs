namespace Tekium.Commander.Core.Settings;

/// <summary>The toolbar's buttons (docs/adr/0033). They always show in this order (the bits are not stored: names are);
/// settings only choose which.</summary>
[Flags]
internal enum ToolbarButtons
{
    None = 0,
    Back = 1 << 0,
    Forward = 1 << 1,
    Up = 1 << 2,
    Refresh = 1 << 3,
    Copy = 1 << 4,
    Move = 1 << 5,
    NewFolder = 1 << 6,
    Delete = 1 << 7,
    Pack = 1 << 8,
    Unpack = 1 << 9,
    TestArchives = 1 << 10,
    Undo = 1 << 11,
    Connections = 1 << 12,
    Rename = 1 << 13,
    Search = 1 << 14,
    CompareContent = 1 << 15,
}
