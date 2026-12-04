using System.Buffers.Binary;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.Ooxml;

/// <summary>
/// What every Office viewer does with the file before reading its package: telling it by its first zip entries,
/// reading it whole, and saying what a compound file is (docs/adr/0038 §3, 0039 §3, 0040 §3).
/// </summary>
internal static class OfficeFile
{
    /// <summary>A zip whose first entries are the format's parts: its signature (docs/adr/0035 §3).</summary>
    internal const int Signature = 90;

    /// <summary>A zip, or an encrypted Office file, named as the format: the content agrees with the name.</summary>
    internal const int NamedAndConsistent = 60;

    /// <summary>The file is held whole in memory while it is read: past this it is not opened.</summary>
    internal const long MaxBytes = 256L * 1024 * 1024;

    private const int ReadChunk = 256 * 1024;

    internal static ReadOnlySpan<byte> OleSignature => [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];

    internal static ReadOnlySpan<byte> ZipSignature => "PK\x03\x04"u8;

    /// <summary>
    /// Walks the zip's local headers in the head: a part under <paramref name="folder"/> (<c>word/</c>) says which
    /// format it is. Stops at an entry whose size comes after its data (it cannot be stepped over) or at the head's end.
    /// </summary>
    internal static bool NamesPartUnder(ReadOnlySpan<byte> head, ReadOnlySpan<byte> folder)
    {
        int at = 0;
        while (at + 30 <= head.Length && head[at..].StartsWith(ZipSignature))
        {
            int flags = BinaryPrimitives.ReadUInt16LittleEndian(head[(at + 6)..]);
            long compressed = BinaryPrimitives.ReadUInt32LittleEndian(head[(at + 18)..]);
            int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(head[(at + 26)..]);
            int extraLength = BinaryPrimitives.ReadUInt16LittleEndian(head[(at + 28)..]);
            if (at + 30 + nameLength > head.Length)
            {
                return false;
            }

            if (head.Slice(at + 30, nameLength).StartsWith(folder))
            {
                return true;
            }

            if ((flags & 0x08) != 0)
            {
                return false;
            }

            long next = at + 30L + nameLength + extraLength + compressed;
            if (next > head.Length)
            {
                return false;
            }

            at = (int)next;
        }

        return false;
    }

    /// <summary>
    /// Why a compound file is not read: Office encrypts a package into one holding an "EncryptedPackage" stream; any
    /// other is a legacy binary file with the wrong name.
    /// </summary>
    internal static UnreadableReason CompoundFileReason(ReadOnlySpan<byte> content) =>
        content.IndexOf("E\0n\0c\0r\0y\0p\0t\0e\0d\0P\0a\0c\0k\0a\0g\0e\0"u8) >= 0
            ? UnreadableReason.Encrypted
            : UnreadableReason.Unsupported;

    /// <summary>The package's main part, by the <c>officeDocument</c> relationship of its root; null when it has none.</summary>
    internal static string? MainPart(OoxmlPackage package)
    {
        foreach (PartRelationship relationship in package.Relationships(string.Empty).Values)
        {
            if (!relationship.External && relationship.Type.EndsWith(PackageNames.OfficeDocumentType, StringComparison.Ordinal))
            {
                return package.Contains(relationship.Target) ? relationship.Target : null;
            }
        }

        return null;
    }

    /// <summary>The whole file, released from the provider as soon as it is read; null with the reason it was not.</summary>
    internal static async ValueTask<(byte[]? Content, OpenViewResult NotRead)> ReadAsync(ViewerSource source, CancellationToken cancellationToken)
    {
        if (source.Probe.Length > MaxBytes)
        {
            return (null, new Unreadable(source.Path, UnreadableReason.Unsupported));
        }

        OpenReadResult open = await source.Provider.OpenReadAsync(source.Path, cancellationToken).ConfigureAwait(false);
        (IReadHandle? handle, OpenViewResult notOpened) = open switch
        {
            Opened opened => (opened.Handle, default(OpenViewResult)),
            NotFound notFound => ((IReadHandle?)null, (OpenViewResult)notFound),
            NotAFile notAFile => (null, notAFile),
            Denied denied => (null, denied),
            Locked locked => (null, locked),
            Unreadable unreadable => (null, unreadable),
            Unavailable unavailable => (null, unavailable),
            Failed failed => (null, failed),
            Cancelled cancelled => (null, cancelled),
        };
        if (handle is null)
        {
            return (null, notOpened);
        }

        await using (handle.ConfigureAwait(false))
        {
            // The length is a hint: the file may have changed since it was listed.
            using var content = new MemoryStream((int)Math.Clamp(source.Probe.Length, 0, MaxBytes));
            byte[] buffer = new byte[ReadChunk];
            while (true)
            {
                ReadResult read = await handle.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                switch (read)
                {
                    case BytesRead { Count: 0 }:
                        return (content.ToArray(), default);
                    case BytesRead got:
                        if (content.Length + got.Count > MaxBytes)
                        {
                            return (null, new Unreadable(source.Path, UnreadableReason.Unsupported));   // grew past the limit since listed
                        }

                        // Into memory: nothing to cancel, and a cancelled write would throw instead of ending the read.
                        await content.WriteAsync(buffer.AsMemory(0, got.Count), CancellationToken.None).ConfigureAwait(false);
                        break;
                    case Unreadable unreadable:
                        return (null, unreadable);
                    case Unavailable unavailable:
                        return (null, unavailable);
                    case Failed failed:
                        return (null, failed);
                    case Cancelled cancelled:
                        return (null, cancelled);
                }
            }
        }
    }
}
