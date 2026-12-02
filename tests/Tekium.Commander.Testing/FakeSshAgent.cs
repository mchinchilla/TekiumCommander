using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;

namespace Tekium.Commander.Testing;

/// <summary>
/// An ssh-agent that answers what a test says, on its own Unix socket: refusals, garbage, silence. Each request is
/// handed to <c>answer</c>, which returns the raw bytes to send back (framing included) or null to never answer.
/// </summary>
internal sealed class FakeSshAgent : IDisposable
{
    private readonly string _folder;
    private readonly Socket _listener;
    private readonly Func<byte[], byte[]?> _answer;
    private readonly List<Socket> _held = [];
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _serving;
    private int _requests;

    public FakeSshAgent(Func<byte[], byte[]?> answer)
    {
        _answer = answer;
        // Short on purpose: a Unix socket path holds at most 103 bytes on macOS.
        _folder = Path.Combine(Path.GetTempPath(), "tka-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_folder);
        SocketPath = Path.Combine(_folder, "s");
        _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _listener.Bind(new UnixDomainSocketEndPoint(SocketPath));
        _listener.Listen(16);
        // Accepts asynchronously: on macOS, closing a socket does not wake a thread blocked in Accept.
        _serving = Task.Run(ServeAsync);
    }

    public string SocketPath { get; }

    /// <summary>How many requests arrived.</summary>
    public int Requests => Volatile.Read(ref _requests);

    /// <summary>A whole message: length, then the body.</summary>
    public static byte[] Frame(byte[] body)
    {
        byte[] framed = new byte[4 + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(framed, (uint)body.Length);
        body.CopyTo(framed, 4);
        return framed;
    }

    /// <summary>SSH_AGENT_IDENTITIES_ANSWER listing these public key blobs.</summary>
    public static byte[] Identities(params byte[][] blobs)
    {
        using var body = new MemoryStream();
        body.WriteByte(12);
        Write(body, (uint)blobs.Length);
        foreach (byte[] blob in blobs)
        {
            WriteString(body, blob);
            WriteString(body, Encoding.ASCII.GetBytes("test key"));
        }

        return Frame(body.ToArray());
    }

    /// <summary>SSH_AGENT_FAILURE.</summary>
    public static byte[] Failure() => Frame([5]);

    /// <summary>The public key blob of an OpenSSH .pub file.</summary>
    public static byte[] BlobOf(string publicKeyFile) => Convert.FromBase64String(File.ReadAllText(publicKeyFile).Split(' ')[1]);

    /// <summary>The request's message type: 11 lists keys, 13 asks for a signature.</summary>
    public static byte TypeOf(byte[] request) => request[0];

    public void Dispose()
    {
        _stop.Cancel();
        _serving.Wait(TimeSpan.FromSeconds(5));
        _listener.Dispose();
        _stop.Dispose();
        lock (_held)
        {
            foreach (Socket socket in _held)
            {
                socket.Dispose();
            }
        }

        Directory.Delete(_folder, recursive: true);
    }

    private static void Write(Stream stream, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }

    private static void WriteString(Stream stream, byte[] value)
    {
        Write(stream, (uint)value.Length);
        stream.Write(value);
    }

    private async Task ServeAsync()
    {
        while (true)
        {
            Socket client;
            try
            {
                client = await _listener.AcceptAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is SocketException or ObjectDisposedException or OperationCanceledException)
            {
                return;   // disposed
            }

            try
            {
                using var stream = new NetworkStream(client, ownsSocket: false);
                byte[] header = new byte[4];
                await stream.ReadExactlyAsync(header, _stop.Token).ConfigureAwait(false);
                byte[] request = new byte[BinaryPrimitives.ReadUInt32BigEndian(header)];
                await stream.ReadExactlyAsync(request, _stop.Token).ConfigureAwait(false);
                Interlocked.Increment(ref _requests);
                if (_answer(request) is { } reply)
                {
                    await client.SendAsync(reply, _stop.Token).ConfigureAwait(false);
                    client.Dispose();
                }
                else
                {
                    lock (_held)
                    {
                        _held.Add(client);   // silent: kept open, never answered
                    }
                }
            }
            catch (Exception exception) when (exception is SocketException or ObjectDisposedException or IOException or OperationCanceledException)
            {
                client.Dispose();
            }
        }
    }
}
