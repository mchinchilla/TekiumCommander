using Tekium.Commander.Abstractions.Packing;

namespace Tekium.Commander.Core.Modules;

/// <summary>A packer and the module that offered it: it goes away with that module (docs/adr/0042).</summary>
/// <param name="Packer">The packer.</param>
/// <param name="ModuleId">The module that registered it.</param>
internal readonly record struct RegisteredPacker(IArchivePacker Packer, string ModuleId);
