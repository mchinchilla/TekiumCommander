namespace Tekium.Commander.Plugin.Archives.Zip;

/// <summary>The archive's central directory was read.</summary>
internal readonly record struct Parsed(ZipIndex Index);
