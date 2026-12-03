namespace Tekium.Commander.Core.Settings;

/// <summary>What the window is made of (docs/adr/0028). The OS may grant less than asked; the app then stays solid.</summary>
internal enum WindowMaterial
{
    /// <summary>Opaque layers: today's look, and the cheapest.</summary>
    Solid,

    /// <summary>Layers slightly see-through, the desktop behind unblurred.</summary>
    Translucent,

    /// <summary>The desktop behind blurred by the OS compositor (acrylic, Mica, vibrancy).</summary>
    Blurred,
}
