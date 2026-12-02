using System.Runtime.InteropServices;

namespace Tekium.Commander.FileSystem.Interop;

/// <summary>BY_HANDLE_FILE_INFORMATION (52 bytes). FILETIMEs are split in two halves, as Win32 lays them out.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ByHandleFileInformation
{
    public uint FileAttributes;
    public uint CreationLow;
    public uint CreationHigh;
    public uint LastAccessLow;
    public uint LastAccessHigh;
    public uint LastWriteLow;
    public uint LastWriteHigh;
    public uint VolumeSerialNumber;
    public uint FileSizeHigh;
    public uint FileSizeLow;
    public uint NumberOfLinks;
    public uint FileIndexHigh;
    public uint FileIndexLow;
}
