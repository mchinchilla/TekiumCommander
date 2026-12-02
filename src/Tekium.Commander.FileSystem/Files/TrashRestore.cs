using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.FileSystem.Files;

/// <summary>Moves a trashed entry back to where it was, never replacing what is there now.</summary>
internal static class TrashRestore
{
    public static RestoreResult MoveBack(ILocalFiles files, TrashedEntry entry)
    {
        VfsPath inTrash = VfsPath.Local(entry.Token);
        if (entry.Token.Length == 0 || files.Stat(inTrash).Value is NotFound)
        {
            return new NotFound(entry.Original);   // the trash was emptied
        }

        return files.Rename(inTrash, entry.Original, RenameMode.NoReplace) switch
        {
            Renamed => new Restored(),
            AlreadyExists => new AlreadyExists(entry.Original),
            NotFound => new NotFound(entry.Original),   // the folder it was in is gone
            Denied => new Denied(entry.Original),
            Locked locked => new Failed(locked.Path, 0),
            CrossDevice => new Failed(entry.Original, 0),
            InvalidName => new Failed(entry.Original, 0),
            Unavailable => new Failed(entry.Original, 0),   // the local disk is never out of reach
            Failed failed => failed,
            Cancelled cancelled => cancelled,
        };
    }
}
