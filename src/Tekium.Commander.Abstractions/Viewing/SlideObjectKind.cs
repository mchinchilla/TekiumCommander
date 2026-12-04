namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>What a <see cref="SlideObject"/> is.</summary>
public enum SlideObjectKind
{
    /// <summary>A chart.</summary>
    Chart,

    /// <summary>A diagram whose drawing the file does not carry.</summary>
    Diagram,

    /// <summary>An object of another program, or anything else.</summary>
    Embedded,

    /// <summary>A video or a sound.</summary>
    Media,
}
