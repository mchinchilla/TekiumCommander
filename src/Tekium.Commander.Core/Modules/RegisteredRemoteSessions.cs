using Tekium.Commander.Abstractions.Connections;

namespace Tekium.Commander.Core.Modules;

/// <summary>A remote scheme's sessions and the module that registered them, so they go away with it (docs/adr/0055).</summary>
/// <param name="Sessions">The sessions.</param>
/// <param name="ModuleId">The module that registered them.</param>
internal readonly record struct RegisteredRemoteSessions(IRemoteSessions Sessions, string ModuleId);
