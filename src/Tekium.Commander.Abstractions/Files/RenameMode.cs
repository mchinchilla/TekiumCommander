namespace Tekium.Commander.Abstractions.Files;

/// <summary>What a rename does when the target exists.</summary>
public enum RenameMode
{
    /// <summary>Fail with <see cref="AlreadyExists"/>, atomically: nothing is replaced, even by a racing process.</summary>
    NoReplace = 0,

    /// <summary>Replace an existing file at the target, atomically. Never replaces a directory.</summary>
    Replace = 1,
}
