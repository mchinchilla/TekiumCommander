namespace Tekium.Commander.Core.Settings;

/// <summary>
/// Where the main window was when the app last closed (docs/adr/0045): its normal place even when maximized, so
/// leaving maximized goes back to it. Each value in the unit the windowing system takes it in, never converted.
/// </summary>
/// <param name="X">Left edge, in screen pixels; negative on a screen left of the main one.</param>
/// <param name="Y">Top edge, in screen pixels.</param>
/// <param name="Width">Width, in device-independent units.</param>
/// <param name="Height">Height, in device-independent units.</param>
/// <param name="Maximized">Whether it filled its screen.</param>
internal sealed record WindowPlacement(int X, int Y, double Width, double Height, bool Maximized);
