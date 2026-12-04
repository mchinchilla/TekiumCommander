using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Core.Viewing;

/// <summary>
/// A viewer opened the file. The receiver owns the content and disposes it before any of <paramref name="ModuleIds"/>
/// unloads (docs/adr/0035 §7).
/// </summary>
/// <param name="Text">The lines to show.</param>
/// <param name="ModuleIds">
/// The modules the content holds objects of: the viewer's first, then the provider's of the file and of every archive
/// it is inside. Their handles stay open while the file is shown.
/// </param>
internal readonly record struct ViewOpened(TextView Text, IReadOnlyList<string> ModuleIds);
