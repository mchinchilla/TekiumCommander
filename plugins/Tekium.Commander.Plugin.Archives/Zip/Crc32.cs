namespace Tekium.Commander.Plugin.Archives.Zip;

/// <summary>
/// The zip CRC-32 (reflected polynomial 0xEDB88320). Uses the ARM instruction where there is one (same polynomial);
/// a table otherwise. x86's crc32 instruction is CRC-32C, a different polynomial, so it does not apply.
/// </summary>
internal struct Crc32
{
    private static readonly uint[] Table = BuildTable();

    private uint _state;

    public Crc32() => _state = uint.MaxValue;

    public readonly uint Value => ~_state;

    public void Append(ReadOnlySpan<byte> data)
    {
        if (!System.Runtime.Intrinsics.Arm.Crc32.Arm64.IsSupported)
        {
            AppendPortable(data);
            return;
        }

        uint crc = _state;
        while (data.Length >= sizeof(ulong))
        {
            crc = System.Runtime.Intrinsics.Arm.Crc32.Arm64.ComputeCrc32(crc, BitConverter.ToUInt64(data));
            data = data[sizeof(ulong)..];
        }

        foreach (byte value in data)
        {
            crc = System.Runtime.Intrinsics.Arm.Crc32.ComputeCrc32(crc, value);
        }

        _state = crc;
    }

    /// <summary>The table path, used where there is no CRC instruction; callable on its own so tests run it everywhere.</summary>
    public void AppendPortable(ReadOnlySpan<byte> data)
    {
        uint crc = _state;
        foreach (byte value in data)
        {
            crc = Table[(byte)(crc ^ value)] ^ (crc >> 8);
        }

        _state = crc;
    }

    private static uint[] BuildTable()
    {
        uint[] table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            uint value = i;
            for (int bit = 0; bit < 8; bit++)
            {
                value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;
            }

            table[i] = value;
        }

        return table;
    }
}
