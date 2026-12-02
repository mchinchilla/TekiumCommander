using System.Security.Cryptography;
using System.Text;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Plugin.Sftp.Trust;
using Xunit;

namespace Tekium.Commander.Plugin.Sftp.Tests;

/// <summary>OpenSSH's known_hosts format, as sshd(8) documents it under SSH_KNOWN_HOSTS FILE FORMAT.</summary>
public sealed class KnownHostsTests
{
    private static readonly byte[] KeyA = Blob("ssh-ed25519", 1);
    private static readonly byte[] KeyB = Blob("ssh-ed25519", 2);
    private static readonly byte[] RsaKey = Blob("ssh-rsa", 3);

    [Theory]
    [InlineData("example.com", 22, true)]
    [InlineData("EXAMPLE.com", 22, true)]
    [InlineData("example.com", 2222, false)]
    [InlineData("other.com", 22, false)]
    public void APlainNameMatchesItsHostOnPortTwentyTwo(string host, int port, bool known) =>
        Assert.Equal(known, Lookup($"example.com {Line(KeyA)}", host, port).Known.Count == 1);

    [Theory]
    [InlineData("example.com", 2222, true)]
    [InlineData("example.com", 22, false)]
    public void ABracketedNameMatchesOnlyItsPort(string host, int port, bool known) =>
        Assert.Equal(known, Lookup($"[example.com]:2222 {Line(KeyA)}", host, port).Known.Count == 1);

    [Theory]
    [InlineData("a.example.com", true)]
    [InlineData("b.example.com", true)]
    [InlineData("example.com", false)]
    [InlineData("bad.example.com", false)]
    [InlineData("a1.other.org", true)]
    [InlineData("abc.other.org", false)]
    public void PatternsListsWildcardsAndNegation(string host, bool known) =>
        Assert.Equal(known, Lookup($"*.example.com,!bad.example.com,a?.other.org {Line(KeyA)}", host, 22).Known.Count == 1);

    [Fact]
    public void AHashedNameMatchesWithoutRevealingIt()
    {
        string text = $"{Hashed("example.com")} {Line(KeyA)}\n{Hashed("[example.com]:2222")} {Line(KeyB)}";

        Assert.Equal([KeyA], Lookup(text, "example.com", 22).Known);
        Assert.Equal([KeyB], Lookup(text, "example.com", 2222).Known);
        Assert.Empty(Lookup(text, "other.com", 22).Known);
    }

    [Fact]
    public void EveryMatchingLineCountsAndRevokedKeysAreKeptApart()
    {
        string text = $"""
            # a comment

            example.com {Line(KeyA)}
            example.com {Line(RsaKey)}
            @revoked * {Line(KeyB)}
            @cert-authority *.example.com {Line(KeyB)}
            """;

        HostKeys keys = Lookup(text, "example.com", 22);

        Assert.Equal([KeyA, RsaKey], keys.Known);
        Assert.Equal([KeyB], keys.Revoked);
        Assert.Equal(["ssh-ed25519", "ssh-rsa"], keys.KnownTypes);
    }

    [Theory]
    [InlineData("example.com")]
    [InlineData("example.com ssh-ed25519")]
    [InlineData("example.com ssh-ed25519 not-base64!")]
    [InlineData("@unknown example.com ssh-ed25519 AAAA")]
    public void AMalformedLineIsSkippedNotFatal(string line) =>
        Assert.Equal([KeyA], Lookup($"{line}\nexample.com {Line(KeyA)}", "example.com", 22).Known);

    [Theory]
    [InlineData("Trusted", "example.com {A}")]
    [InlineData("Unknown", "other.com {A}")]
    [InlineData("Changed", "example.com {B}")]
    [InlineData("Changed", "example.com {RSA}")]
    [InlineData("Revoked", "example.com {A}\n@revoked example.com {A}")]
    public void TheOfferedKeyIsJudgedAgainstWhatIsKnown(string expected, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        HostKeys keys = Lookup(text.Replace("{A}", Line(KeyA), StringComparison.Ordinal).Replace("{B}", Line(KeyB), StringComparison.Ordinal).Replace("{RSA}", Line(RsaKey), StringComparison.Ordinal), "example.com", 22);

        HostKeyVerdict verdict = keys.Judge(KeyA);

        Assert.Equal(Enum.Parse<HostKeyVerdict>(expected), verdict);
    }

    private static HostKeys Lookup(string text, string host, int port) =>
        KnownHosts.Parse(text).Lookup(Authority(host, port));

    internal static VfsAuthority Authority(string host, int port) =>
        VfsAuthority.TryCreate("u", host, port, out VfsAuthority? authority) ? authority : throw new InvalidOperationException();

    internal static string Line(byte[] blob) => $"{Type(blob)} {Convert.ToBase64String(blob)}";

    /// <summary>An SSH public key blob: the key type as an SSH string, then key material.</summary>
    internal static byte[] Blob(string type, byte fill)
    {
        byte[] name = Encoding.ASCII.GetBytes(type);
        byte[] blob = new byte[4 + name.Length + 32];
        blob[3] = (byte)name.Length;
        name.CopyTo(blob, 4);
        blob.AsSpan(4 + name.Length).Fill(fill);
        return blob;
    }

    private static string Type(byte[] blob) => Encoding.ASCII.GetString(blob, 4, blob[3]);

    private static string Hashed(string host)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(20);
#pragma warning disable CA5350 // known_hosts hashes names with HMAC-SHA1: the format, not our choice.
        byte[] hash = HMACSHA1.HashData(salt, Encoding.ASCII.GetBytes(host));
#pragma warning restore CA5350
        return $"|1|{Convert.ToBase64String(salt)}|{Convert.ToBase64String(hash)}";
    }
}
