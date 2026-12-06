using Tekium.Commander.Abstractions.Connections;

namespace Tekium.Commander.Core.Modules;

/// <summary>A source of servers and the module that offered it, so it goes away with that module (docs/adr/0052).</summary>
/// <param name="Source">The source.</param>
/// <param name="ModuleId">The module that registered it.</param>
internal readonly record struct RegisteredConnectionSource(IConnectionSource Source, string ModuleId);
