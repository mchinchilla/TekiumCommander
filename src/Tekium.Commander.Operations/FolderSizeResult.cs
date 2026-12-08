namespace Tekium.Commander.Operations;

/// <summary>How measuring a folder ended (docs/adr/0057).</summary>
internal union FolderSizeResult(FolderSize, FolderSizeCancelled);
