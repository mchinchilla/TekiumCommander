using System.Text.Json;

namespace Tekium.Commander.Core.Settings;

/// <summary>The "packing" object of settings.json (docs/adr/0047). Elements: anything but false keeps the default, on.</summary>
internal sealed class PackingDocument
{
    public JsonElement SkipDsStore { get; set; }

    public JsonElement SkipAppleDouble { get; set; }
}
