using System.Text.Json;

namespace Tekium.Commander.Core.Settings;

/// <summary>
/// The "window" part of settings.json (docs/adr/0045). All four numbers or none: a place missing one, or with one no
/// screen could have, is no place, and the window opens where it would the first time.
/// </summary>
internal static class WindowCodec
{
    /// <summary>Farther than any desktop reaches, in pixels or units; past it the value is not a screen's.</summary>
    public const int MaxExtent = 100_000;

    public static WindowPlacement? Read(JsonElement window)
    {
        if (window.ValueKind != JsonValueKind.Object
            || CoordinateOf(window, "x") is not { } x
            || CoordinateOf(window, "y") is not { } y
            || SizeOf(window, "width") is not { } width
            || SizeOf(window, "height") is not { } height)
        {
            return null;
        }

        bool maximized = window.TryGetProperty("maximized", out JsonElement value) && value.ValueKind == JsonValueKind.True;
        return new WindowPlacement(x, y, width, height, maximized);
    }

    public static WindowDocument? Write(WindowPlacement? placement) => placement is null
        ? null
        : new WindowDocument
        {
            X = placement.X,
            Y = placement.Y,
            Width = placement.Width,
            Height = placement.Height,
            Maximized = placement.Maximized,
        };

    private static int? CoordinateOf(JsonElement window, string name) =>
        window.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt32(out int coordinate) && coordinate is >= -MaxExtent and <= MaxExtent
            ? coordinate
            : null;

    private static double? SizeOf(JsonElement window, string name) =>
        window.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number
        && value.TryGetDouble(out double size) && size is > 0 and <= MaxExtent
            ? size
            : null;
}
