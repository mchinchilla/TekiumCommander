using System.IO.Enumeration;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.FileSystem.Reading;

/// <summary>
/// Projects each entry straight into a <see cref="DirectoryListingBuilder"/>: no per-entry allocation.
/// Errors are captured through <see cref="ContinueOnError"/> instead of thrown (invariant 3).
/// Names only: reads nothing that needs a stat on Unix (name and the dirent type), so it costs a fraction of a full
/// read on a directory whose inodes are not cached (docs/adr/0012).
/// </summary>
internal sealed class CollectingEnumerator : FileSystemEnumerator<byte>
{
    private readonly DirectoryListingBuilder _builder;
    private readonly bool _namesOnly;
    private readonly bool _constructed;

    public CollectingEnumerator(string directory, DirectoryListingBuilder builder, bool namesOnly)
        : base(directory, Options)
    {
        _builder = builder;
        _namesOnly = namesOnly;
        _constructed = true;
    }

    /// <summary>Error raised while opening the directory (reported during construction).</summary>
    public int? OpenError { get; private set; }

    /// <summary>First error raised after the directory was open: the listing is partial.</summary>
    public int? ReadError { get; private set; }

    private static EnumerationOptions Options { get; } = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
    };

    protected override byte TransformEntry(ref FileSystemEntry entry)
    {
        if (_namesOnly)
        {
            // IsDirectory comes from the dirent type (a stat only for links and unknown types); Attributes would stat.
            ReadOnlySpan<char> name = entry.FileName;
            FileEntryAttributes pending = FileEntryAttributes.MetadataPending;
            if (name.Length > 0 && name[0] == '.')
            {
                pending |= FileEntryAttributes.Hidden;
            }

            _builder.Add(name, entry.IsDirectory ? FileEntryKind.Directory : FileEntryKind.File, pending, 0, 0);
            return 0;
        }

        FileAttributes attributes = entry.Attributes;
        bool isDirectory = entry.IsDirectory;
        FileEntryKind kind;
        FileEntryAttributes traits = FileEntryAttributes.None;
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            kind = FileEntryKind.SymbolicLink;
            if (isDirectory)
            {
                traits |= FileEntryAttributes.LinkToDirectory;
            }
        }
        else
        {
            kind = isDirectory ? FileEntryKind.Directory : FileEntryKind.File;
        }

        if ((attributes & FileAttributes.Hidden) != 0)
        {
            traits |= FileEntryAttributes.Hidden;
        }

        if ((attributes & FileAttributes.ReadOnly) != 0)
        {
            traits |= FileEntryAttributes.ReadOnly;
        }

        if ((attributes & FileAttributes.System) != 0)
        {
            traits |= FileEntryAttributes.System;
        }

        long size = kind == FileEntryKind.File ? entry.Length : 0;
        _builder.Add(entry.FileName, kind, traits, size, entry.LastWriteTimeUtc.UtcTicks);
        return 0;
    }

    protected override bool ContinueOnError(int error)
    {
        // Called from the base constructor when the directory cannot be opened, before _constructed is set.
        if (!_constructed)
        {
            OpenError = error;
        }
        else
        {
            ReadError ??= error;
        }

        return true;
    }
}
