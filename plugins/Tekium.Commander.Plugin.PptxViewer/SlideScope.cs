using System.Xml.Linq;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>What one slide's shapes are read against.</summary>
/// <param name="Colors">The slide's colours, with its own and its layout's map overrides.</param>
/// <param name="Layout">Its layout; null when the file gives none.</param>
/// <param name="Master">Its master; null when the file gives none.</param>
/// <param name="DefaultTextStyle">The presentation's <c>defaultTextStyle</c>, the bottom of every text's style chain.</param>
/// <param name="SlideNumber">Its number, from 1.</param>
internal sealed record SlideScope(ColorContext Colors, SlideTemplate? Layout, SlideTemplate? Master, XElement? DefaultTextStyle, int SlideNumber);
