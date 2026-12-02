namespace Tekium.Commander.Core.Transfers;

/// <summary>What the user can answer to a conflict.</summary>
public enum ConflictAction
{
    /// <summary>Replace the existing file.</summary>
    Overwrite,

    /// <summary>Replace it only if it is older than the incoming one; otherwise skip.</summary>
    OverwriteOlder,

    /// <summary>Keep the existing file.</summary>
    Skip,

    /// <summary>Copy the incoming file under an alternative name.</summary>
    Rename,

    /// <summary>Stop the operation.</summary>
    Cancel,
}
