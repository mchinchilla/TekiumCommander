using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Plugin.Sftp.Trust;

/// <summary>
/// A known_hosts file, read the way OpenSSH reads it (sshd(8), SSH_KNOWN_HOSTS FILE FORMAT): plain, bracketed with a
/// port, hashed, wildcard and negated names; <c>@revoked</c> lines. <c>@cert-authority</c> lines sign certificates,
/// which are not supported: they are skipped, never taken as a host's own key. A line that cannot be read is skipped.
/// </summary>
internal sealed class KnownHosts
{
    private readonly List<KnownHostLine> _lines;

    private KnownHosts(List<KnownHostLine> lines) => _lines = lines;

    public static KnownHosts Empty { get; } = new([]);

    public IReadOnlyList<KnownHostLine> Lines => _lines;

    public static KnownHosts Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<KnownHostLine> lines = [];
        foreach (string raw in text.Split('\n'))
        {
            string[] fields = raw.Trim().Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length == 0 || fields[0][0] == '#')
            {
                continue;
            }

            bool revoked = false;
            int first = 0;
            if (fields[0][0] == '@')
            {
                if (fields[0] != "@revoked")
                {
                    continue;   // @cert-authority, or a marker this reader does not know
                }

                revoked = true;
                first = 1;
            }

            if (fields.Length < first + 3 || Decode(fields[first + 2]) is not { } key || TypeOf(key) != fields[first + 1])
            {
                continue;
            }

            lines.Add(new KnownHostLine(fields[first], revoked, key));
        }

        return new KnownHosts(lines);
    }

    /// <summary>Every key of every file that names this server.</summary>
    public static HostKeys Lookup(IEnumerable<KnownHosts> files, VfsAuthority authority)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(authority);
        string name = NameOf(authority);
        List<byte[]> known = [];
        List<byte[]> revoked = [];
        foreach (KnownHosts file in files)
        {
            foreach (KnownHostLine line in file._lines)
            {
                if (Matches(line.Hosts, name))
                {
                    (line.Revoked ? revoked : known).Add(line.Key);
                }
            }
        }

        return new HostKeys(known, revoked);
    }

    public HostKeys Lookup(VfsAuthority authority) => Lookup([this], authority);

    /// <summary>How OpenSSH names a server in the file: the bare host on port 22, <c>[host]:port</c> otherwise.</summary>
    public static string NameOf(VfsAuthority authority)
    {
        ArgumentNullException.ThrowIfNull(authority);
        return authority.Port == 22 ? authority.Host : string.Create(CultureInfo.InvariantCulture, $"[{authority.Host}]:{authority.Port}");
    }

    /// <summary>The key type a blob starts with, as an SSH string.</summary>
    public static string? TypeOf(ReadOnlySpan<byte> blob)
    {
        if (blob.Length < 4)
        {
            return null;
        }

        uint length = BinaryPrimitives.ReadUInt32BigEndian(blob);
        return length == 0 || length > blob.Length - 4 ? null : Encoding.ASCII.GetString(blob.Slice(4, (int)length));
    }

    private static byte[]? Decode(string base64)
    {
        byte[] buffer = new byte[base64.Length];
        return Convert.TryFromBase64String(base64, buffer, out int written) ? buffer[..written] : null;
    }

    private static bool Matches(string hosts, string name)
    {
        if (hosts.StartsWith("|1|", StringComparison.Ordinal))
        {
            return MatchesHashed(hosts, name);
        }

        // Any negated match rules the line out, whatever else matches (sshd(8)).
        bool matched = false;
        foreach (string pattern in hosts.Split(','))
        {
            if (pattern.Length > 0 && pattern[0] == '!')
            {
                if (Wildcard(pattern.AsSpan(1), name))
                {
                    return false;
                }
            }
            else
            {
                matched |= Wildcard(pattern, name);
            }
        }

        return matched;
    }

    private static bool MatchesHashed(string hosts, string name)
    {
        string[] parts = hosts.Split('|');   // "", "1", salt, hash
        if (parts.Length != 4 || Decode(parts[2]) is not { } salt || Decode(parts[3]) is not { } hash)
        {
            return false;
        }

#pragma warning disable CA5350 // known_hosts hashes names with HMAC-SHA1: the format, not our choice.
        byte[] computed = HMACSHA1.HashData(salt, Encoding.ASCII.GetBytes(name));
#pragma warning restore CA5350
        return CryptographicOperations.FixedTimeEquals(computed, hash);
    }

    /// <summary>'*' for any run, '?' for one character; names compare without case.</summary>
    private static bool Wildcard(ReadOnlySpan<char> pattern, ReadOnlySpan<char> name)
    {
        int p = 0, n = 0, star = -1, mark = 0;
        while (n < name.Length)
        {
            if (p < pattern.Length && (pattern[p] == '?' || char.ToLowerInvariant(pattern[p]) == char.ToLowerInvariant(name[n])))
            {
                p++;
                n++;
            }
            else if (p < pattern.Length && pattern[p] == '*')
            {
                star = p++;
                mark = n;
            }
            else if (star >= 0)
            {
                p = star + 1;
                n = ++mark;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }

        return p == pattern.Length;
    }
}
