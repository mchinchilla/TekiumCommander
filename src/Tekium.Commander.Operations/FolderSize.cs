namespace Tekium.Commander.Operations;

/// <summary>What is under a folder, as Space measures it (docs/adr/0057).</summary>
/// <param name="Bytes">Every file's size added up; links count nothing.</param>
/// <param name="Files">Regular files under it, at any depth; links, devices and sockets are not counted.</param>
/// <param name="Folders">Folders under it, at any depth; not itself.</param>
/// <param name="Unread">Folders that could not be listed (denied, gone, a lost connection): what is in them is not counted.</param>
internal readonly record struct FolderSize(long Bytes, long Files, long Folders, long Unread)
{
    /// <summary>Nothing was left out: the size is the folder's, not a lower bound.</summary>
    public bool IsComplete => Unread == 0;
}
