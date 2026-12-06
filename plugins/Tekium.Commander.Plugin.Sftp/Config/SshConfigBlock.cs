namespace Tekium.Commander.Plugin.Sftp.Config;

/// <summary>
/// A <c>Host</c> line's patterns, which the lines under it apply to; or a <c>Match</c> line, which this reader does not
/// evaluate, so its lines apply to nothing (docs/adr/0052). A block in a file included under another block applies only
/// where that one does too: <c>ssh -G</c> treats an <c>Include</c> under <c>Host</c> as conditional.
/// </summary>
internal sealed class SshConfigBlock(IReadOnlyList<string> patterns, bool isMatch, SshConfigBlock? scope)
{
    public IReadOnlyList<string> Patterns => patterns;

    /// <summary>
    /// As OpenSSH: a negated pattern that matches rules the block out, otherwise any pattern that matches rules it in.
    /// Patterns are matched against the name as given, never against a <c>HostName</c> (checked with <c>ssh -G</c>).
    /// </summary>
    public bool Matches(string host)
    {
        if (isMatch || (scope is not null && !scope.Matches(host)))
        {
            return false;
        }

        bool matched = false;
        foreach (string pattern in patterns)
        {
            if (pattern.Length > 0 && pattern[0] == '!')
            {
                if (Wildcard(pattern.AsSpan(1), host))
                {
                    return false;
                }
            }
            else if (Wildcard(pattern, host))
            {
                matched = true;
            }
        }

        return matched;
    }

    /// <summary><c>*</c> is any run of characters, <c>?</c> one; letters match in either case.</summary>
    public static bool Wildcard(ReadOnlySpan<char> pattern, ReadOnlySpan<char> text)
    {
        int p = 0;
        int t = 0;
        int star = -1;
        int resume = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && (pattern[p] == '?' || char.ToLowerInvariant(pattern[p]) == char.ToLowerInvariant(text[t])))
            {
                p++;
                t++;
            }
            else if (p < pattern.Length && pattern[p] == '*')
            {
                star = p++;
                resume = t;
            }
            else if (star >= 0)
            {
                p = star + 1;
                t = ++resume;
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
