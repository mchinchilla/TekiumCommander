namespace Tekium.Commander.Abstractions.Files;

/// <summary>Why content could not be read (<see cref="Unreadable"/>).</summary>
public enum UnreadableReason
{
    /// <summary>Damaged or truncated: the data does not match its own structure or checksum.</summary>
    Damaged,

    /// <summary>Encrypted, and no key was given.</summary>
    Encrypted,

    /// <summary>A valid format or method this build cannot read.</summary>
    Unsupported,
}
