using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.DocxViewer;

/// <summary>Everything about a run but its text: neighbouring runs that agree on it become one.</summary>
internal readonly record struct RunFormat(RunStyle Style, double Size, uint? Color, string? Link);
