namespace Tekium.Commander.Abstractions.Modules;

/// <summary>
/// Files whose name ends in <paramref name="Suffix"/> open as a folder of the provider for <paramref name="Scheme"/>.
/// Data only: the host matches names itself, so no plugin code runs while browsing (docs/adr/0016).
/// </summary>
/// <param name="Suffix">A dot and a name, e.g. <c>.zip</c> or <c>.tar.gz</c>; matched ignoring case, longest wins.</param>
/// <param name="Scheme">The scheme of the provider that reads it.</param>
public readonly record struct ArchiveFormat(string Suffix, string Scheme);
