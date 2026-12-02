namespace Tekium.Commander.Plugin.Archives;

/// <summary>Which of two entries with the same name an archive's tree keeps (docs/adr/0017, 0019).</summary>
internal enum DuplicateRule
{
    /// <summary>The first one: zip, where a second entry is an anomaly.</summary>
    FirstWins,

    /// <summary>The last one: tar, where appending a newer version is how an archive is updated.</summary>
    LastWins,
}
