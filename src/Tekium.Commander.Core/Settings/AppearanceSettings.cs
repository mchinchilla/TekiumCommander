namespace Tekium.Commander.Core.Settings;

/// <summary>How the window looks (docs/adr/0028). The defaults are the look of docs/adr/0027.</summary>
internal sealed record AppearanceSettings(WindowMaterial Material, CornerStyle Corners, RowDensity Density)
{
    public static AppearanceSettings Default { get; } = new(WindowMaterial.Solid, CornerStyle.Rounded, RowDensity.Normal);
}
