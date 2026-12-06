using System.Globalization;
using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Plugin.Sftp.Config;

/// <summary>
/// The user's <c>~/.ssh/config</c>, read the way OpenSSH reads it, as far as an SFTP client needs (docs/adr/0052):
/// <list type="bullet">
/// <item><c>Host</c> blocks with <c>*</c>, <c>?</c> and <c>!</c> patterns, matched against the name as given;</item>
/// <item>for each keyword the first value that applies wins, except <c>IdentityFile</c>, which adds up;</item>
/// <item><c>HostName</c>, <c>User</c>, <c>Port</c>, <c>IdentityFile</c>, <c>IdentitiesOnly</c>, and whether a
/// <c>ProxyJump</c> or <c>ProxyCommand</c> applies;</item>
/// <item><c>Include</c>, relative to the OpenSSH folder, with <c>*</c> and <c>?</c> in the file name, 16 deep;</item>
/// <item><c>~</c> and the <c>%h %r %p %u %d %%</c> tokens.</item>
/// </list>
/// <c>Match</c> blocks are not evaluated: their lines apply to no host. Every other keyword is skipped. The file is only
/// read, never written.
/// </summary>
internal sealed class SshConfig
{
    /// <summary>Bigger than any hand-written config: past it, a file is not one.</summary>
    public const int MaxFileBytes = 1024 * 1024;

    /// <summary>OpenSSH's own limit on nested includes.</summary>
    public const int MaxIncludeDepth = 16;

    /// <summary>Hosts offered in the connections window, at most.</summary>
    public const int MaxAliases = 512;

    private readonly List<SshConfigEntry> _entries = [];
    private readonly List<(string Name, SshConfigBlock Block)> _candidates = [];
    private readonly List<string> _aliases = [];
    private readonly string _folder;
    private readonly string _home;
    private readonly string _localUser;

    private SshConfig(string folder, string localUser)
    {
        _folder = folder;
        _home = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(folder)) ?? folder;
        _localUser = localUser;
    }

    /// <summary>The concrete names of every <c>Host</c> line, in order: no wildcard, no negation, no space.</summary>
    public IReadOnlyList<string> Aliases => _aliases;

    /// <summary>Reads <c>config</c> in <paramref name="sshFolder"/>, and what it includes. No file is an empty config.</summary>
    /// <param name="sshFolder">The OpenSSH folder: <c>~/.ssh</c>, or the one tests name. <c>~</c> is its parent.</param>
    /// <param name="localUser">The account when none is configured, and <c>%u</c>.</param>
    public static SshConfigRead Read(string sshFolder, string localUser)
    {
        var config = new SshConfig(sshFolder, localUser);
        if (!config.Parse(Path.Combine(sshFolder, "config"), depth: 0, block: null, scope: null))
        {
            return new SshConfigUnreadable();
        }

        // A name is offered only where its own block applies to it: not under a Match, nor in a file included under a
        // block it does not match. Such a name would resolve to nothing configured.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach ((string name, SshConfigBlock block) in config._candidates)
        {
            if (config._aliases.Count < MaxAliases && block.Matches(name) && seen.Add(name))
            {
                config._aliases.Add(name);
            }
        }

        return config;
    }

    /// <summary>What applies to <paramref name="host"/>, as <c>ssh -G host</c> would say.</summary>
    public SshHostOptions Resolve(string host, int defaultPort)
    {
        string? hostName = null;
        string? user = null;
        int? port = null;
        bool? identitiesOnly = null;
        string? proxy = null;
        var files = new List<string>();
        foreach (SshConfigEntry entry in _entries)
        {
            if (entry.Block is { } block && !block.Matches(host))
            {
                continue;
            }

            string value = entry.Values.Count > 0 ? entry.Values[0] : string.Empty;
            switch (entry.Keyword)
            {
                case "HOSTNAME":
                    hostName ??= value;
                    break;
                case "USER":
                    user ??= value;
                    break;
                case "PORT":
                    if (port is null && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number is >= 1 and <= 65535)
                    {
                        port = number;
                    }

                    break;
                case "IDENTITYFILE":
                    if (value.Length > 0 && !value.Equals("none", StringComparison.OrdinalIgnoreCase))
                    {
                        files.Add(value);
                    }

                    break;
                case "IDENTITIESONLY":
                    identitiesOnly ??= value.Equals("yes", StringComparison.OrdinalIgnoreCase);
                    break;
                case "PROXYJUMP":
                case "PROXYCOMMAND":
                    proxy ??= value;
                    break;
                default:
                    break;   // a keyword this client has no use for
            }
        }

        string resolvedHost = hostName is null ? host : Expand(hostName, host, string.Empty, 0, hostOnly: true);
        string resolvedUser = user ?? _localUser;
        int resolvedPort = port ?? defaultPort;
        var expanded = new string[files.Count];
        for (int i = 0; i < expanded.Length; i++)
        {
            string file = Expand(files[i], resolvedHost, resolvedUser, resolvedPort, hostOnly: false);
            // Full and in the system's form: "~/.ssh/key" on Windows is "C:\Users\me\.ssh\key", not "C:\Users\me/.ssh/key".
            expanded[i] = Path.GetFullPath(Path.IsPathFullyQualified(file) ? file : Path.Combine(_home, file));
        }

        return new SshHostOptions(
            resolvedHost,
            resolvedUser,
            resolvedPort,
            expanded,
            identitiesOnly ?? false,
            proxy is not null && !proxy.Equals("none", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// What applies to a connection to <paramref name="authority"/>: the alias that resolves to exactly that user, host
    /// and port, as the connections window offered it; otherwise the host name itself, as <c>ssh user@host</c> would.
    /// </summary>
    public SshHostOptions For(VfsAuthority authority, int defaultPort)
    {
        ArgumentNullException.ThrowIfNull(authority);
        foreach (string alias in _aliases)
        {
            SshHostOptions options = Resolve(alias, defaultPort);
            if (options.Port == authority.Port && options.User == authority.User
                && string.Equals(options.HostName, authority.Host, StringComparison.OrdinalIgnoreCase))
            {
                return options;
            }
        }

        return Resolve(authority.Host, defaultPort);
    }

    /// <param name="file">The file to read; missing is nothing configured.</param>
    /// <param name="depth">How many includes deep this file is.</param>
    /// <param name="block">The block the file's first lines are under.</param>
    /// <param name="scope">The block an <c>Include</c> of this file was under: every block of the file applies only within it.</param>
    private bool Parse(string file, int depth, SshConfigBlock? block, SshConfigBlock? scope)
    {
        string text;
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists)
            {
                return true;   // no file: nothing configured, as OpenSSH
            }

            if (info.Length > MaxFileBytes)
            {
                return false;
            }

            text = File.ReadAllText(file);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;   // the boundary of a file the user owns: becomes SshConfigUnreadable
        }

        foreach (ReadOnlySpan<char> raw in text.AsSpan().EnumerateLines())
        {
            ReadOnlySpan<char> line = raw.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            int end = 0;
            while (end < line.Length && !char.IsWhiteSpace(line[end]) && line[end] != '=')
            {
                end++;
            }

            string keyword = line[..end].ToString().ToUpperInvariant();
            ReadOnlySpan<char> rest = line[end..].TrimStart();
            if (rest.Length > 0 && rest[0] == '=')
            {
                rest = rest[1..].TrimStart();
            }

            List<string> values = Values(rest);
            switch (keyword)
            {
                case "HOST":
                    block = new SshConfigBlock(values, isMatch: false, scope);
                    foreach (string pattern in values)
                    {
                        if (_candidates.Count < MaxAliases * 4 && pattern.AsSpan().IndexOfAny("*?! \t") < 0)
                        {
                            _candidates.Add((pattern, block));
                        }
                    }

                    break;
                case "MATCH":
                    block = new SshConfigBlock([], isMatch: true, scope);
                    break;
                case "INCLUDE":
                    if (depth < MaxIncludeDepth)
                    {
                        foreach (string pattern in values)
                        {
                            foreach (string included in Included(pattern))
                            {
                                // The included lines start under this block, and every block in them applies only within it.
                                if (!Parse(included, depth + 1, block, scope: block))
                                {
                                    return false;
                                }
                            }
                        }
                    }

                    break;
                default:
                    _entries.Add(new SshConfigEntry(keyword, values, block));
                    break;
            }
        }

        return true;
    }

    /// <summary>The files an <c>Include</c> names: relative to the OpenSSH folder, a wildcard only in the file name, sorted.</summary>
    private string[] Included(string pattern)
    {
        string path = Expand(pattern, string.Empty, string.Empty, 0, hostOnly: false);
        if (!Path.IsPathFullyQualified(path))
        {
            path = Path.Combine(_folder, path);
        }

        string name = Path.GetFileName(path);
        if (name.AsSpan().IndexOfAny('*', '?') < 0)
        {
            return [path];
        }

        string? directory = Path.GetDirectoryName(path);
        if (directory is null || !Directory.Exists(directory))
        {
            return [];
        }

        try
        {
            string[] found = Directory.GetFiles(directory, name);
            Array.Sort(found, StringComparer.Ordinal);
            return found;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];   // a folder that cannot be listed includes nothing, as a glob that matches nothing
        }
    }

    /// <summary>Values separated by spaces; a double-quoted value may hold spaces; an unquoted <c>#</c> starts a comment.</summary>
    private static List<string> Values(ReadOnlySpan<char> rest)
    {
        var values = new List<string>();
        int i = 0;
        while (i < rest.Length)
        {
            while (i < rest.Length && char.IsWhiteSpace(rest[i]))
            {
                i++;
            }

            if (i == rest.Length || rest[i] == '#')
            {
                break;   // "Host web # work" names web only, as ssh -G reads it
            }

            if (rest[i] == '"')
            {
                int close = rest[(i + 1)..].IndexOf('"');
                int stop = close < 0 ? rest.Length : i + 1 + close;
                values.Add(rest[(i + 1)..stop].ToString());
                i = Math.Min(stop + 1, rest.Length);
            }
            else
            {
                int start = i;
                while (i < rest.Length && !char.IsWhiteSpace(rest[i]))
                {
                    i++;
                }

                values.Add(rest[start..i].ToString());
            }
        }

        return values;
    }

    /// <summary><c>~</c> at the start, then the tokens; in a <c>HostName</c> only <c>%h</c> and <c>%%</c>, as OpenSSH.</summary>
    private string Expand(string value, string host, string user, int port, bool hostOnly)
    {
        string text = !hostOnly && (value == "~" || value.StartsWith("~/", StringComparison.Ordinal)) ? _home + value[1..] : value;
        if (!text.Contains('%', StringComparison.Ordinal))
        {
            return text;
        }

        var result = new System.Text.StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '%' || i + 1 == text.Length)
            {
                result.Append(text[i]);
                continue;
            }

            char token = text[++i];
            switch (token)
            {
                case '%':
                    result.Append('%');
                    break;
                case 'h':
                    result.Append(host);
                    break;
                case 'r' when !hostOnly:
                    result.Append(user);
                    break;
                case 'p' when !hostOnly:
                    result.Append(port.ToString(CultureInfo.InvariantCulture));
                    break;
                case 'u' when !hostOnly:
                    result.Append(_localUser);
                    break;
                case 'd' when !hostOnly:
                    result.Append(_home);
                    break;
                default:
                    result.Append('%').Append(token);   // a token this client does not know stays as written
                    break;
            }
        }

        return result.ToString();
    }
}
