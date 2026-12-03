using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Tekium.Commander.Core.Settings;

namespace Tekium.Commander.App.Views;

/// <summary>
/// Puts the user's look on a window (docs/adr/0028) by overriding the brand's resources in the window's own dictionary.
/// The defaults add nothing: a window with today's look resolves every resource from Brand.axaml, as before.
/// The styles read these keys with DynamicResource, so a change shows at once.
/// </summary>
internal static class WindowLook
{
    private static readonly string[] ShapeKeys =
        ["TcPanelRadius", "TcRowRadius", "ControlCornerRadius", "OverlayCornerRadius", "TcRowHeight", "TcRowPadding"];

    private static readonly string[] LayerKeys = ["TcPanelBrush", "TcChipBrush"];

    /// <summary>Corners and row height. Dialogs get them too (<see cref="CopyShape"/>).</summary>
    public static void ApplyShape(Window window, AppearanceSettings look)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(look);
        IResourceDictionary resources = window.Resources;
        bool square = look.Corners == CornerStyle.Square;
        Set(resources, "TcPanelRadius", square ? new CornerRadius(0) : null);
        Set(resources, "TcRowRadius", square ? new CornerRadius(0) : null);
        Set(resources, "ControlCornerRadius", square ? new CornerRadius(0) : null);
        Set(resources, "OverlayCornerRadius", square ? new CornerRadius(0) : null);
        (object? height, object? padding) = look.Density switch
        {
            RowDensity.Compact => ((object?)20.0, (object?)new Thickness(8, 1)),
            RowDensity.Comfortable => (26.0, new Thickness(8, 4)),
            RowDensity.Normal => (null, null),
            _ => throw new ArgumentOutOfRangeException(nameof(look), look.Density, null),
        };
        Set(resources, "TcRowHeight", height);
        Set(resources, "TcRowPadding", padding);
    }

    /// <summary>A dialog takes its owner's corners: one look across the app.</summary>
    public static void CopyShape(Window owner, Window dialog)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(dialog);
        foreach (string key in ShapeKeys)
        {
            if (owner.Resources.TryGetValue(key, out object? value))
            {
                dialog.Resources[key] = value;
            }
        }
    }

    /// <summary>
    /// Asks the system for the material; the layers turn see-through only once it is granted
    /// (<see cref="ApplyLayers"/>), so a refused request leaves the window as solid as before. Returns whether a
    /// see-through material was asked for and is not granted now; the system may still grant it later.
    /// </summary>
    public static bool RequestMaterial(Window window, WindowMaterial material)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.TransparencyLevelHint = material switch
        {
            WindowMaterial.Solid => [],
            WindowMaterial.Translucent => [WindowTransparencyLevel.Transparent],
            WindowMaterial.Blurred => [WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.Blur],
            _ => throw new ArgumentOutOfRangeException(nameof(material), material, null),
        };
        return ApplyLayers(window, material);
    }

    /// <summary>
    /// The window background and the raised layers, by what the system granted. Blurred lets more through than
    /// translucent: unblurred, the desktop behind would fight the text. Returns whether a see-through material was
    /// asked for and refused.
    /// </summary>
    public static bool ApplyLayers(Window window, WindowMaterial material)
    {
        ArgumentNullException.ThrowIfNull(window);
        bool granted = window.ActualTransparencyLevel != WindowTransparencyLevel.None;
        (double background, double layers) = material switch
        {
            WindowMaterial.Solid => (1.0, 1.0),
            WindowMaterial.Translucent => (0.8, 0.88),
            WindowMaterial.Blurred => (0.5, 0.55),
            _ => throw new ArgumentOutOfRangeException(nameof(material), material, null),
        };

        IResourceDictionary resources = window.Resources;
        if (material == WindowMaterial.Solid || !granted)
        {
            foreach (string key in LayerKeys)
            {
                resources.Remove(key);
            }

            window.Background = Brush(window, "TcInkBrush");
            return material != WindowMaterial.Solid;
        }

        window.Background = SeeThrough(window, "TcInkBrush", background);
        resources["TcPanelBrush"] = SeeThrough(window, "TcPanelBrush", layers);
        resources["TcChipBrush"] = SeeThrough(window, "TcChipBrush", layers);
        return false;
    }

    private static void Set(IResourceDictionary resources, string key, object? value)
    {
        if (value is null)
        {
            resources.Remove(key);
        }
        else
        {
            resources[key] = value;
        }
    }

    /// <summary>The brand's brush, from the application: the window's own override is never the source.</summary>
    private static IBrush Brush(Window window, string key) =>
        Application.Current?.TryGetResource(key, window.ActualThemeVariant, out object? found) == true && found is IBrush brush
            ? brush
            : throw new InvalidOperationException($"Brand resource '{key}' is missing.");

    private static SolidColorBrush SeeThrough(Window window, string key, double opacity) =>
        Brush(window, key) is ISolidColorBrush solid
            ? new SolidColorBrush(solid.Color, solid.Opacity * opacity)
            : throw new InvalidOperationException($"Brand resource '{key}' is not a solid color.");
}
