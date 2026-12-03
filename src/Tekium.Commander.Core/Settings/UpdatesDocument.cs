using System.Text.Json;

namespace Tekium.Commander.Core.Settings;

/// <summary>The "updates" object of settings.json (docs/adr/0032).</summary>
internal sealed class UpdatesDocument
{
    /// <summary>An element, not a bool: anything but false leaves the check on.</summary>
    public JsonElement Check { get; set; }

    /// <summary>Absent when the built-in address is used.</summary>
    public string? Feed { get; set; }
}
