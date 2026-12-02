namespace Tekium.Commander.Abstractions.Modules;

/// <summary>
/// Entry point of a module. Built-in modules (the local file system) and plugins (M4) use this same contract,
/// so the plugin path is exercised from day one. See docs/adr/0005.
/// </summary>
public interface ITekiumModule
{
    /// <summary>Stable identifier, reverse-DNS style (<c>tekium.filesystem.local</c>). Never translated.</summary>
    string Id { get; }

    /// <summary>Registers what the module contributes. Called once, at startup, on the UI thread.</summary>
    /// <param name="registry">Where to register.</param>
    void Register(IModuleRegistry registry);
}
