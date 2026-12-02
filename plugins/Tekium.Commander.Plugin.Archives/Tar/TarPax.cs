using System.Globalization;
using System.Text;

namespace Tekium.Commander.Plugin.Archives.Tar;

/// <summary>
/// A PAX extended header ("x"): records "length key=value\n" that override the next entry's header. Only the keys
/// that change what is listed or where data lies are kept; a malformed record makes the archive damaged, since a
/// size it carried may be what locates every later header.
/// </summary>
internal sealed class TarPax
{
    public string? Path { get; private set; }

    public string? LinkPath { get; private set; }

    public long? Size { get; private set; }

    public long? MtimeTicks { get; private set; }

    /// <summary>A GNU sparse file described through PAX.</summary>
    public bool Sparse { get; private set; }

    /// <summary>The sparse file's real name and size, which GNU puts in PAX instead of path and size.</summary>
    public string? SparseName { get; private set; }

    public long? SparseSize { get; private set; }

    /// <returns>Whether every record was well formed.</returns>
    public bool TryAdd(ReadOnlySpan<byte> records)
    {
        while (records.Length > 0)
        {
            int space = records.IndexOf((byte)' ');
            if (space <= 0 || !int.TryParse(records[..space], NumberStyles.None, CultureInfo.InvariantCulture, out int length)
                || length <= space + 1 || length > records.Length || records[length - 1] != (byte)'\n')
            {
                return false;
            }

            ReadOnlySpan<byte> record = records[(space + 1)..(length - 1)];
            int equals = record.IndexOf((byte)'=');
            if (equals <= 0 || !TryKeep(Encoding.UTF8.GetString(record[..equals]), record[(equals + 1)..]))
            {
                return false;
            }

            records = records[length..];
        }

        return true;
    }

    private bool TryKeep(string key, ReadOnlySpan<byte> value)
    {
        switch (key)
        {
            case "path":
                Path = Encoding.UTF8.GetString(value);
                return true;
            case "linkpath":
                LinkPath = Encoding.UTF8.GetString(value);
                return true;
            case "size":
                Size = long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long size) ? size : null;
                return Size is not null;
            case "mtime":
                MtimeTicks = Mtime(value);
                return true;   // an unreadable time is not a broken archive: the entry takes the archive's
            case "GNU.sparse.name":
                Sparse = true;
                SparseName = Encoding.UTF8.GetString(value);
                return true;
            case "GNU.sparse.realsize" or "GNU.sparse.size":
                Sparse = true;
                SparseSize = long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long real) ? real : null;
                return SparseSize is not null;
            default:
                Sparse |= key.StartsWith("GNU.sparse.", StringComparison.Ordinal);
                return true;
        }
    }

    /// <summary>"seconds[.fraction]"; null when out of range or malformed.</summary>
    private static long? Mtime(ReadOnlySpan<byte> value)
    {
        int dot = value.IndexOf((byte)'.');
        ReadOnlySpan<byte> whole = dot < 0 ? value : value[..dot];
        if (!long.TryParse(whole, NumberStyles.None, CultureInfo.InvariantCulture, out long seconds))
        {
            return null;
        }

        long fraction = 0;
        if (dot >= 0)
        {
            ReadOnlySpan<byte> digits = value[(dot + 1)..];
            for (int i = 0; i < 7; i++)
            {
                byte c = i < digits.Length ? digits[i] : (byte)'0';
                if (c is < (byte)'0' or > (byte)'9')
                {
                    return null;
                }

                fraction = (fraction * 10) + (c - '0');
            }
        }

        long ticks = TarNumber.Ticks(seconds, fraction);
        return ticks == 0 ? null : ticks;
    }
}
