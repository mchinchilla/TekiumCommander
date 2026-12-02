using System.Buffers.Binary;

namespace Tekium.Commander.Plugin.Sftp.Agent;

/// <summary>Reads SSH wire data (RFC 4251 §5) from untrusted bytes: every read says whether it fit, none throws.</summary>
internal ref struct WireReader(ReadOnlySpan<byte> data)
{
    private ReadOnlySpan<byte> _rest = data;

    public readonly bool AtEnd => _rest.IsEmpty;

    public bool TryReadByte(out byte value)
    {
        if (_rest.IsEmpty)
        {
            value = 0;
            return false;
        }

        value = _rest[0];
        _rest = _rest[1..];
        return true;
    }

    public bool TryReadUInt32(out uint value)
    {
        if (_rest.Length < 4)
        {
            value = 0;
            return false;
        }

        value = BinaryPrimitives.ReadUInt32BigEndian(_rest);
        _rest = _rest[4..];
        return true;
    }

    /// <summary>A length-prefixed string; its length is checked against what is left, never trusted.</summary>
    public bool TryReadString(out ReadOnlySpan<byte> value)
    {
        if (!TryReadUInt32(out uint length) || length > (uint)_rest.Length)
        {
            value = default;
            return false;
        }

        value = _rest[..(int)length];
        _rest = _rest[(int)length..];
        return true;
    }
}
