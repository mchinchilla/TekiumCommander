namespace Tekium.Commander.FileSystem.Interop;

/// <summary>Constants from macOS sys/attr.h, sys/fcntl.h, sys/stat.h and sys/errno.h used by the bulk reader.</summary>
internal static class MacAttributes
{
    public const ushort AttrBitMapCount = 5;

    public const uint CommonName = 0x00000001;
    public const uint CommonObjectType = 0x00000008;
    public const uint CommonModificationTime = 0x00000400;
    public const uint CommonAccessMask = 0x00020000;
    public const uint CommonFlags = 0x00040000;
    public const uint CommonError = 0x20000000;
    public const uint CommonReturnedAttributes = 0x80000000;
    public const uint FileDataLength = 0x00000200;

    public const ulong OptionPackInvalidAttributes = 0x00000008;

    public const int OpenReadOnly = 0x0000;
    public const int OpenDirectory = 0x00100000;
    public const int OpenCloseOnExec = 0x01000000;

    public const uint ObjectTypeRegular = 1;
    public const uint ObjectTypeDirectory = 2;
    public const uint ObjectTypeSymbolicLink = 5;

    public const uint FlagImmutable = 0x00000002;   // UF_IMMUTABLE
    public const uint FlagHidden = 0x00008000;      // UF_HIDDEN
    public const uint OwnerWrite = 0x80;            // S_IWUSR

    public const int ErrorInterrupted = 4;          // EINTR
    public const int ErrorNotSupported = 45;        // ENOTSUP
}
