using System.Runtime.InteropServices;

namespace Tekium.Commander.FileSystem.Interop;

/// <summary>macOS <c>struct attrlist</c> (sys/attr.h).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct AttrList
{
    public ushort BitmapCount;
    public ushort Reserved;
    public uint CommonAttributes;
    public uint VolumeAttributes;
    public uint DirectoryAttributes;
    public uint FileAttributes;
    public uint ForkAttributes;
}
