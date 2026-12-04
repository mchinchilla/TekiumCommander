namespace Tekium.Commander.App.Operations;

/// <summary>A format the pack dialog offers (docs/adr/0042): what it is called, and the suffix that picks it.</summary>
/// <param name="Name">The format's proper name (ZIP, TAR.GZ), shown as it is.</param>
/// <param name="Suffix">What the archive's name ends in.</param>
internal readonly record struct PackFormat(string Name, string Suffix);
