namespace Tekium.Commander.Plugin.Archives.Tar;

/// <summary>
/// Numeric header fields: octal ASCII padded with spaces or NULs, or GNU base-256 (high bit of the first byte set)
/// for values octal cannot hold. Negative and overflowing values are refused, never wrapped.
/// </summary>
internal static class TarNumber
{
    /// <returns>Whether the field holds a non-negative number; an empty field is 0.</returns>
    public static bool TryRead(ReadOnlySpan<byte> field, out long value)
    {
        value = 0;
        if (field.Length > 0 && (field[0] & 0x80) != 0)
        {
            if (field[0] != 0x80)
            {
                return false;   // 0xFF is a negative number; any other bit pattern there is not a size or a time
            }

            foreach (byte b in field[1..])
            {
                if (value > (long.MaxValue >> 8))
                {
                    return false;
                }

                value = (value << 8) | b;
            }

            return true;
        }

        int i = 0;
        while (i < field.Length && field[i] is (byte)' ' or 0)
        {
            i++;
        }

        for (; i < field.Length; i++)
        {
            byte c = field[i];
            if (c is (byte)' ' or 0)
            {
                break;
            }

            if (c is < (byte)'0' or > (byte)'7' || value > (long.MaxValue >> 3))
            {
                return false;
            }

            value = (value << 3) | (long)(c - '0');
        }

        // Only padding may follow the digits.
        for (; i < field.Length; i++)
        {
            if (field[i] is not ((byte)' ' or 0))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Seconds since 1970 as ticks; 0 (the archive's time) when out of range.</summary>
    public static long Ticks(long seconds, long fractionTicks = 0)
    {
        long max = (DateTime.MaxValue.Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerSecond;
        return seconds is < 0 || seconds >= max ? 0 : DateTime.UnixEpoch.Ticks + (seconds * TimeSpan.TicksPerSecond) + fractionTicks;
    }
}
