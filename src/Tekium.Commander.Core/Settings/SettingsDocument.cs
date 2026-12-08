using System.Text.Json;

namespace Tekium.Commander.Core.Settings;

/// <summary>settings.json as written: values are strings, so one the app does not know costs only that value.</summary>
internal sealed class SettingsDocument
{
    public int Version { get; set; }

    public AppearanceDocument? Appearance { get; set; }

    /// <summary>Absent when the language follows the system.</summary>
    public string? Language { get; set; }

    /// <summary>An element, not a bool: a value of another type costs only this field, not the file.</summary>
    public JsonElement ShowHidden { get; set; }

    public UpdatesDocument? Updates { get; set; }

    public ToolbarDocument? Toolbar { get; set; }

    public PackingDocument? Packing { get; set; }

    /// <summary>An element: tabs of the wrong shape cost only the tabs.</summary>
    public JsonElement? Tabs { get; set; }

    /// <summary>An element: a place of the wrong shape costs only the place (docs/adr/0045).</summary>
    public JsonElement? Window { get; set; }

    /// <summary>An element: connections of the wrong shape cost only the connections (docs/adr/0052).</summary>
    public JsonElement? Connections { get; set; }

    /// <summary>An element: favorites of the wrong shape cost only the favorites (docs/adr/0056).</summary>
    public JsonElement? Favorites { get; set; }

    /// <summary>An element, not a bool: a value of another type costs only this field.</summary>
    public JsonElement FavoritesBar { get; set; }
}
