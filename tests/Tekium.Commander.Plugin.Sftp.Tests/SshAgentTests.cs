using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using Tekium.Commander.Plugin.Sftp.Agent;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.Plugin.Sftp.Tests;

/// <summary>
/// The agent client against untrusted answers (a fake agent) and against OpenSSH's own ssh-agent. Whatever comes
/// back, the client returns a result: never an exception, never a wait without end.
/// </summary>
public sealed class SshAgentTests : IDisposable
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(500);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "tekium-agent-test-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void NoSocketThereIsNoAgent() =>
        Assert.Equal(new AgentUnavailable(AgentProblem.NotRunning), new SshAgent(Path.Combine(_folder, "absent")).List().Value);

    [Fact]
    public void APathNoSocketCanHaveIsNoAgentNotAnException() =>
        Assert.Equal(new AgentUnavailable(AgentProblem.NotRunning), new SshAgent("/tmp/" + new string('a', 200)).List().Value);

    [Fact]
    public void ARefusalIsReportedAsSuch()
    {
        using var agent = new FakeSshAgent(_ => FakeSshAgent.Failure());

        Assert.Equal(new AgentUnavailable(AgentProblem.Refused), new SshAgent(agent.SocketPath).List().Value);
        Assert.Equal(new AgentUnavailable(AgentProblem.Refused), new SshAgent(agent.SocketPath).Sign([1], [2], 0).Value);
    }

    public static TheoryData<string> Garbage => ["empty", "zero length", "huge length", "truncated", "more keys than sent", "trailing bytes", "unknown type"];

    [Theory]
    [MemberData(nameof(Garbage))]
    public void GarbageIsMalformedNeverAnException(string kind)
    {
        byte[] blob = Blob("ssh-ed25519");
        byte[] reply = kind switch
        {
            "empty" => [],
            "zero length" => [0, 0, 0, 0],
            "huge length" => [0x7f, 0xff, 0xff, 0xff, 12],
            "truncated" => FakeSshAgent.Identities(blob)[..^3],
            "more keys than sent" => Patch(FakeSshAgent.Identities(blob), at: 5, count: 2),
            "trailing bytes" => FakeSshAgent.Frame([.. FakeSshAgent.Identities(blob)[4..], 9]),
            _ => FakeSshAgent.Frame([99]),
        };
        using var agent = new FakeSshAgent(_ => reply);

        Assert.Equal(new AgentUnavailable(AgentProblem.Malformed), new SshAgent(agent.SocketPath).List().Value);
    }

    [Fact]
    public void ASilentAgentEndsWithinTheBound()
    {
        using var agent = new FakeSshAgent(_ => null);
        var clock = Stopwatch.StartNew();

        AgentListing listed = new SshAgent(agent.SocketPath, Short, Short).List();

        Assert.Equal(new AgentUnavailable(AgentProblem.NoAnswer), listed.Value);
        Assert.InRange(clock.Elapsed, Short * 0.8, TimeSpan.FromSeconds(3));
    }

    [Fact]
    public void OnlyTheKeyTypesSignedInWithAreListed()
    {
        using var agent = new FakeSshAgent(_ => FakeSshAgent.Identities(
            Blob("ssh-ed25519"), Blob("ssh-ed25519-cert-v01@openssh.com"), Blob("sk-ssh-ed25519@openssh.com"), Blob("ssh-rsa"), Blob("ecdsa-sha2-nistp256")));

        AgentKeys keys = Assert.IsType<AgentKeys>(new SshAgent(agent.SocketPath).List().Value);

        Assert.Equal(["ssh-ed25519", "ssh-rsa", "ecdsa-sha2-nistp256"], keys.Keys.Select(k => k.Type));
    }

    [Fact]
    public void OpenSshsAgentListsItsKeysAndSignsWithSha512ForRsa()
    {
        using OpenSshAgent agent = OpenSshAgent.TryStart(out string? problem) ?? throw Skip(problem);
        string ed25519 = TestKeys.Generate(_folder, "ed", "ed25519");
        string rsa = TestKeys.Generate(_folder, "rsa", "rsa");
        agent.Add(ed25519);
        agent.Add(rsa);
        var client = new SshAgent(agent.SocketPath);

        AgentKeys keys = Assert.IsType<AgentKeys>(client.List().Value);
        Assert.Equal([FakeSshAgent.BlobOf(ed25519 + ".pub"), FakeSshAgent.BlobOf(rsa + ".pub")], keys.Keys.Select(k => k.Blob));

        AgentSigned signed = Assert.IsType<AgentSigned>(client.Sign(keys.Keys[1].Blob, [1, 2, 3], SshAgent.RsaSha512).Value);
        Assert.Equal("rsa-sha2-512", KnownHostsName(signed.Signature));
        AgentSigned sha1 = Assert.IsType<AgentSigned>(client.Sign(keys.Keys[1].Blob, [1, 2, 3], 0).Value);
        Assert.Equal("ssh-rsa", KnownHostsName(sha1.Signature));
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static string KnownHostsName(byte[] signature) => Trust.KnownHosts.TypeOf(signature) ?? "";

    /// <summary>A blob that names its type and carries a few bytes; enough for listing, which never parses keys.</summary>
    private static byte[] Blob(string type)
    {
        byte[] name = Encoding.ASCII.GetBytes(type);
        byte[] blob = new byte[4 + name.Length + 4 + 3];
        BinaryPrimitives.WriteUInt32BigEndian(blob, (uint)name.Length);
        name.CopyTo(blob, 4);
        BinaryPrimitives.WriteUInt32BigEndian(blob.AsSpan(4 + name.Length), 3);
        return blob;
    }

    private static byte[] Patch(byte[] message, int at, uint count)
    {
        BinaryPrimitives.WriteUInt32BigEndian(message.AsSpan(at), count);
        return message;
    }

    private static InvalidOperationException Skip(string? problem)
    {
        Assert.Skip("No ssh-agent: " + problem);
        return new InvalidOperationException();
    }
}
