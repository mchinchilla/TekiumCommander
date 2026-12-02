using System.Runtime.InteropServices;

namespace Tekium.Commander.FileSystem.Interop;

/// <summary>Win32 OVERLAPPED, used only to pass a read offset to a synchronous handle. No event, no completion port.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ReadOffset
{
    public nuint Internal;
    public nuint InternalHigh;
    public uint OffsetLow;
    public uint OffsetHigh;
    public nint Event;
}
