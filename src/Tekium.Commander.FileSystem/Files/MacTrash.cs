using System.Runtime.InteropServices;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.FileSystem.Interop;

namespace Tekium.Commander.FileSystem.Files;

/// <summary>
/// The macOS trash through <c>-[NSFileManager trashItemAtURL:resultingItemURL:error:]</c>: the same trash Finder uses,
/// in <c>~/.Trash</c> or the volume's <c>.Trashes/uid</c>. Restoring renames the entry back, without replacing.
/// </summary>
internal sealed class MacTrash(ILocalFiles files) : ILocalTrash
{
    // NSCocoaErrorDomain codes, read from NSFileManager on this OS (docs/adr/0013).
    private const nint NoSuchFile = 4;               // NSFileNoSuchFileError
    private const nint NoPermission = 513;           // NSFileWriteNoPermissionError
    private const nint FeatureUnsupported = 3328;    // NSFeatureUnsupportedError: no trash on this volume

    private static readonly Lazy<bool> FoundationLoaded =
        new(() => NativeLibrary.TryLoad("/System/Library/Frameworks/Foundation.framework/Foundation", out _));

    public ValueTask<TrashResult> TrashAsync(VfsPath path, CancellationToken cancellationToken) =>
        ValueTask.FromResult(cancellationToken.IsCancellationRequested ? new Cancelled() : Trash(path));

    public ValueTask<RestoreResult> RestoreAsync(TrashedEntry entry, CancellationToken cancellationToken) =>
        ValueTask.FromResult(cancellationToken.IsCancellationRequested ? new Cancelled() : TrashRestore.MoveBack(files, entry));

    private static TrashResult Trash(VfsPath path)
    {
        if (!FoundationLoaded.Value)
        {
            return new NoTrash(path);
        }

        nint pool = ObjectiveC.PushPool();
        try
        {
            nint text = ObjectiveC.SendUtf8(ObjectiveC.GetClass("NSString"), ObjectiveC.Selector("stringWithUTF8String:"), path.Path);
            nint url = ObjectiveC.Send(ObjectiveC.GetClass("NSURL"), ObjectiveC.Selector("fileURLWithPath:"), text);
            nint manager = ObjectiveC.Send(ObjectiveC.GetClass("NSFileManager"), ObjectiveC.Selector("defaultManager"));
            if (ObjectiveC.SendTrash(manager, ObjectiveC.Selector("trashItemAtURL:resultingItemURL:error:"), url, out nint resulting, out nint error))
            {
                // Without the resulting URL the entry is in the trash but cannot be put back: undo reports it as emptied.
                string token = resulting == 0 ? string.Empty : PathOf(resulting);
                return new Trashed(new TrashedEntry(path, token));
            }

            nint code = error == 0 ? 0 : ObjectiveC.SendInteger(error, ObjectiveC.Selector("code"));
            return code switch
            {
                NoSuchFile => new NotFound(path),
                NoPermission => new Denied(path),
                FeatureUnsupported => new NoTrash(path),
                _ => new Failed(path, (int)code),
            };
        }
        finally
        {
            ObjectiveC.PopPool(pool);
        }
    }

    private static string PathOf(nint url)
    {
        nint text = ObjectiveC.Send(url, ObjectiveC.Selector("path"));
        nint utf8 = text == 0 ? 0 : ObjectiveC.Send(text, ObjectiveC.Selector("UTF8String"));
        return utf8 == 0 ? string.Empty : Marshal.PtrToStringUTF8(utf8) ?? string.Empty;
    }
}
