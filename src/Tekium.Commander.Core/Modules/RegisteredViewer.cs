using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Core.Modules;

/// <summary>A viewer and the module that offered it, so whatever it opens goes away with that module (docs/adr/0035 §7).</summary>
/// <param name="Viewer">The viewer.</param>
/// <param name="ModuleId">The module that registered it.</param>
internal readonly record struct RegisteredViewer(IFileViewer Viewer, string ModuleId);
