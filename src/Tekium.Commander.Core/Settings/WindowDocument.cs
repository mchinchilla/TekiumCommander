namespace Tekium.Commander.Core.Settings;

/// <summary>The "window" object of settings.json as written (docs/adr/0045). Read by <see cref="WindowCodec"/>, field by field.</summary>
internal sealed class WindowDocument
{
    public int X { get; set; }

    public int Y { get; set; }

    public double Width { get; set; }

    public double Height { get; set; }

    public bool Maximized { get; set; }
}
