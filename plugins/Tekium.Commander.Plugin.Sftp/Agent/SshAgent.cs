using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using Tekium.Commander.Plugin.Sftp.Trust;

namespace Tekium.Commander.Plugin.Sftp.Agent;

/// <summary>
/// A client of the user's ssh-agent over its Unix socket (draft-miller-ssh-agent): lists keys and asks for
/// signatures, so private keys never enter this process. Synchronous: SSH.NET signs synchronously, on its own thread.
/// Every call opens its own connection and is bounded in time; the agent's answers are untrusted input.
/// No SSH.NET type here: the module builds this while registering, which must not load the library.
/// </summary>
/// <param name="socketPath">The agent's socket (<c>SSH_AUTH_SOCK</c>).</param>
/// <param name="listTimeout">Bound for listing keys.</param>
/// <param name="signTimeout">Bound for a signature, longer: an agent may wait for the user to confirm.</param>
internal sealed class SshAgent(string socketPath, TimeSpan listTimeout, TimeSpan signTimeout)
{
    /// <summary>OpenSSH's agent refuses messages larger than this; so does this client.</summary>
    public const int MaxMessage = 256 * 1024;

    /// <summary>SSH_AGENT_RSA_SHA2_512: an RSA key signs with SHA-512, not SHA-1.</summary>
    public const uint RsaSha512 = 4;

    private const byte Failure = 5;
    private const byte RequestIdentities = 11;
    private const byte IdentitiesAnswer = 12;
    private const byte SignRequest = 13;
    private const byte SignResponse = 14;

    public SshAgent(string socketPath)
        : this(socketPath, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30))
    {
    }

    /// <summary>The key types signed in with; others (certificates, security keys) are skipped (docs/adr/0023).</summary>
    public static bool IsSupported(string type) =>
        type is "ssh-ed25519" or "ssh-rsa" or "ecdsa-sha2-nistp256" or "ecdsa-sha2-nistp384" or "ecdsa-sha2-nistp521";

    public AgentListing List()
    {
        byte[]? reply = Exchange([RequestIdentities], listTimeout, out AgentProblem problem);
        if (reply is null)
        {
            return new AgentUnavailable(problem);
        }

        var reader = new WireReader(reply);
        if (!reader.TryReadByte(out byte type) || type != IdentitiesAnswer)
        {
            return new AgentUnavailable(type == Failure ? AgentProblem.Refused : AgentProblem.Malformed);
        }

        if (!reader.TryReadUInt32(out uint count))
        {
            return new AgentUnavailable(AgentProblem.Malformed);
        }

        List<AgentIdentity> keys = [];
        for (uint i = 0; i < count; i++)
        {
            if (!reader.TryReadString(out ReadOnlySpan<byte> blob) || !reader.TryReadString(out _))
            {
                return new AgentUnavailable(AgentProblem.Malformed);
            }

            if (KnownHosts.TypeOf(blob) is { } keyType && IsSupported(keyType))
            {
                keys.Add(new AgentIdentity(blob.ToArray(), keyType));
            }
        }

        return reader.AtEnd ? new AgentKeys(keys) : new AgentUnavailable(AgentProblem.Malformed);
    }

    public AgentSignResult Sign(byte[] blob, byte[] data, uint flags)
    {
        ArgumentNullException.ThrowIfNull(blob);
        ArgumentNullException.ThrowIfNull(data);
        byte[] request = new byte[1 + 4 + blob.Length + 4 + data.Length + 4];
        request[0] = SignRequest;
        int at = 1;
        at = Put(request, at, blob);
        at = Put(request, at, data);
        BinaryPrimitives.WriteUInt32BigEndian(request.AsSpan(at), flags);

        byte[]? reply = Exchange(request, signTimeout, out AgentProblem problem);
        if (reply is null)
        {
            return new AgentUnavailable(problem);
        }

        var reader = new WireReader(reply);
        if (!reader.TryReadByte(out byte type) || type != SignResponse)
        {
            return new AgentUnavailable(type == Failure ? AgentProblem.Refused : AgentProblem.Malformed);
        }

        return reader.TryReadString(out ReadOnlySpan<byte> signature) && reader.AtEnd && KnownHosts.TypeOf(signature) is not null
            ? new AgentSigned(signature.ToArray())
            : new AgentUnavailable(AgentProblem.Malformed);
    }

    private static int Put(byte[] buffer, int at, byte[] value)
    {
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(at), (uint)value.Length);
        value.CopyTo(buffer, at + 4);
        return at + 4 + value.Length;
    }

    /// <summary>One request, one reply (its body, without the length), or null and why.</summary>
    private byte[]? Exchange(ReadOnlySpan<byte> request, TimeSpan timeout, out AgentProblem problem)
    {
        // A path no Unix socket can have (sun_path holds 104 bytes on macOS and the BSDs, 108 on Linux, with the NUL)
        // is no agent, not an exception from the endpoint.
        int limit = OperatingSystem.IsLinux() ? 107 : 103;
        if (socketPath.Length == 0 || Encoding.UTF8.GetByteCount(socketPath) > limit)
        {
            problem = AgentProblem.NotRunning;
            return null;
        }

        try
        {
            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            socket.SendTimeout = (int)timeout.TotalMilliseconds;
            socket.ReceiveTimeout = (int)timeout.TotalMilliseconds;
            socket.Connect(new UnixDomainSocketEndPoint(socketPath));

            byte[] framed = new byte[4 + request.Length];
            BinaryPrimitives.WriteUInt32BigEndian(framed, (uint)request.Length);
            request.CopyTo(framed.AsSpan(4));
            socket.Send(framed);

            // One bound for the whole answer, however it arrives.
            long deadline = Stopwatch.GetTimestamp() + (long)(timeout.TotalSeconds * Stopwatch.Frequency);
            byte[] header = new byte[4];
            if (ReceiveAll(socket, header, deadline) is { } headerProblem)
            {
                problem = headerProblem;
                return null;
            }

            uint length = BinaryPrimitives.ReadUInt32BigEndian(header);
            if (length is 0 or > MaxMessage)
            {
                problem = AgentProblem.Malformed;
                return null;
            }

            byte[] body = new byte[length];
            if (ReceiveAll(socket, body, deadline) is { } bodyProblem)
            {
                problem = bodyProblem;
                return null;
            }

            problem = default;
            return body;
        }
        catch (SocketException exception)
        {
            problem = exception.SocketErrorCode == SocketError.TimedOut ? AgentProblem.NoAnswer : AgentProblem.NotRunning;
            return null;
        }
    }

    /// <summary>
    /// Fills <paramref name="buffer"/>; null once it is full. <see cref="AgentProblem.Malformed"/> when the agent closed
    /// the connection before the whole message arrived, <see cref="AgentProblem.NoAnswer"/> when the bound passed.
    /// </summary>
    /// <remarks>
    /// Waits with <see cref="Socket.Poll(TimeSpan, SelectMode)"/>, never in a <see cref="Socket.Receive(byte[], int, int, SocketFlags)"/>
    /// bounded by <see cref="Socket.ReceiveTimeout"/>: on Windows, a receive blocked that way on a Unix socket sometimes
    /// misses the agent closing the connection and waits out the whole bound, while a poll sees it. Measured in a
    /// Windows 11 VM under load: 1 to 3 misses in 3200 exchanges with the blocking receive, none in 32 000 with the poll.
    /// </remarks>
    private static AgentProblem? ReceiveAll(Socket socket, byte[] buffer, long deadline)
    {
        int read = 0;
        while (read < buffer.Length)
        {
            TimeSpan left = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), deadline);
            if (left <= TimeSpan.Zero || !socket.Poll(left, SelectMode.SelectRead))
            {
                return AgentProblem.NoAnswer;
            }

            int got = socket.Receive(buffer, read, buffer.Length - read, SocketFlags.None);
            if (got == 0)
            {
                return AgentProblem.Malformed;
            }

            read += got;
        }

        return null;
    }
}
