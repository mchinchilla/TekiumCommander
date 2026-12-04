using System.Text.Json;

namespace Tekium.Commander.Core.Settings;

/// <summary>The "toolbar" object of settings.json (docs/adr/0033). Elements: a value of another type costs only itself.</summary>
internal sealed class ToolbarDocument
{
    public JsonElement Visible { get; set; }

    public JsonElement Labels { get; set; }

    /// <summary>Button names in their fixed order; an unknown name is skipped.</summary>
    public JsonElement Buttons { get; set; }

    /// <summary>
    /// Every button the version that wrote the file had (docs/adr/0044): one missing here is newer than the list, and
    /// shows until turned off. Absent, the nine of docs/adr/0033.
    /// </summary>
    public JsonElement Offered { get; set; }
}
