using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Core.Transfers;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Operations;
using Tekium.Commander.Plugin.Sftp.Connecting;
using Tekium.Commander.Plugin.Sftp.Files;
using Tekium.Commander.Plugin.Sftp.Sessions;
using Tekium.Commander.Plugin.Sftp.Trust;
using Tekium.Commander.Testing;

namespace Tekium.Commander.Benchmarks;

/// <summary>
/// The SFTP plugin over a slow link (docs/adr/0023 §4), against OpenSSH's own sftp client on the same server and the
/// same link: listing 10 000 entries and 1 000 links, uploading 100 small files, and a large file both ways. The link
/// is the OpenSSH test server with netem delaying every packet it sends, so a round trip gains that much. Informative:
/// PLAN.md §4 has no SFTP budget. Needs Docker; reads none of the user's SSH files (docs/adr/0021).
/// </summary>
internal static class SftpBenchmark
{
    public const string Name = "SftpWan";

    private const int ListRounds = 5;
    private const int CopyRounds = 3;

    /// <returns>Problems that kept it from measuring; empty when it measured.</returns>
    public static async Task<List<string>> RunAsync(string[] args)
    {
        List<string> failures = [];
        int rtt = Option(args, "--rtt", 50);
        long size = Option(args, "--size", 1024) * (1L << 20);
        bool trace = args.Contains("--trace");
        string phase = OptionText(args, "--phase") ?? "all";
        // Files a copy handles at once; by default what the providers allow (docs/adr/0024, step 4 measures it).
        int? width = args.Contains("--width") ? Option(args, "--width", 1) : null;
        (SshTestServer? server, string? problem) = await SshTestServer.StartShapeableAsync(traceRequests: trace);
        using SshTestServer? started = server;
        if (server is null)
        {
            failures.Add($"{Name}: not measured, {problem}");
            return failures;
        }

        string work = Path.Combine(Path.GetTempPath(), "tekium-bench-sftp");
        if (Directory.Exists(work))
        {
            Directory.Delete(work, recursive: true);
        }

        Directory.CreateDirectory(work);
        string key = Path.Combine(work, "id_ed25519");
        Run("ssh-keygen", ["-q", "-t", "ed25519", "-N", "", "-f", key]);
        server.Authorize(await File.ReadAllTextAsync(key + ".pub").ConfigureAwait(false));
        VfsAuthority authority = VfsAuthority.TryCreate(SshTestServer.User, SshTestServer.Host, server.Port, out VfsAuthority? a) ? a : throw new InvalidOperationException();
        string knownHosts = Path.Combine(work, "known_hosts");
        await File.WriteAllTextAsync(knownHosts, $"{KnownHosts.NameOf(authority)} {server.PublicKey("ssh-ed25519")}\n").ConfigureAwait(false);

        // Remote setup, before any latency.
        string home = SshTestServer.Home;
        server.Exec("sh", "-c", $"cd {home} && printf x > target.txt && mkdir many links up small-cli && cd many && seq 1 10000 | sed 's/^/f/' | xargs touch && cd ../links && for i in $(seq 1 1000); do ln -s ../target.txt l$i; done");
        string small = Path.Combine(work, "small");
        Directory.CreateDirectory(small);
        byte[] four = new byte[4096];
        for (int i = 0; i < 100; i++)
        {
            RandomNumberGenerator.Fill(four);
            await File.WriteAllBytesAsync(Path.Combine(small, $"s{i:D3}.bin"), four).ConfigureAwait(false);
        }

        string big = Path.Combine(work, "big.bin");
        WriteRandom(big, size);
        Directory.CreateDirectory(Path.Combine(work, "down"));

        var connector = new SshConnector(new HostKeyStore([knownHosts], null), new DecliningPrompts(), new SshIdentities([key]), null);
        await using var sessions = new SftpSessions(connector.ConnectAsync);
        var provider = new SftpFileSystem(sessions);
        var catalog = new ModuleCatalog();
        catalog.Load(new LocalFileSystemModule());
        catalog.Load(new SftpBenchModule(provider));
        var sftp = new SftpCli(server.Port, key, knownHosts, work);

        if (trace)
        {
            await TraceAsync(server, catalog, provider, Remote: path => new VfsPath("sftp", path) { Authority = authority }, small, home).ConfigureAwait(false);
            return failures;
        }

        server.AddLatency(rtt);
        Console.WriteLine($"{Name}: round trip +{rtt} ms (netem on the server's sends only), Docker on loopback, Release; large file {size >> 20} MB, freshly written (in the page cache); width {(width is { } w ? w.ToString(CultureInfo.InvariantCulture) : "from the providers")}");
        VfsPath Remote(string path) => new("sftp", path) { Authority = authority };

        // Connect once, untimed: every engine number below is on an open connection, as after the first navigation.
        _ = await provider.StatAsync(Remote(home), CancellationToken.None).ConfigureAwait(false);

        // Each CLI run starts sftp, which pays its process start, handshake and sign-in; measured alone and subtracted,
        // so both sides are compared on an open connection.
        double overhead = Median(Times(ListRounds, () => sftp.Batch("pwd")));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  sftp CLI start, handshake and sign-in: {overhead:F0} ms (subtracted from every CLI time below)"));

        if (phase is "all" or "list")
        {
            Report("list 10 000 entries", await TimesAsync(ListRounds, () => ListAsync(provider, Remote(home + "/many"), 10_000, failures)).ConfigureAwait(false),
                Times(ListRounds, () => sftp.Batch("ls -l many")), overhead);
        }

        if (phase is "all" or "links")
        {
            Report("list 1 000 links", await TimesAsync(ListRounds, () => ListAsync(provider, Remote(home + "/links"), 1_000, failures)).ConfigureAwait(false),
                Times(ListRounds, () => sftp.Batch("ls -l links")), overhead);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"    ({Name}: sftp's ls -l shows links as links and resolves no target; the engine also learns whether each points to a folder)"));
        }

        if (phase is "all" or "small")
        {
            Report("upload 100 files of 4 KB", await TimesAsync(CopyRounds, async () =>
                {
                    server.Exec("sh", "-c", $"rm -rf {home}/up/small");
                    return await CopyAsync(catalog, width, VfsPath.Local(small), Remote(home + "/up"), 100, failures).ConfigureAwait(false);
                }).ConfigureAwait(false),
                Times(CopyRounds, () =>
                {
                    server.Exec("sh", "-c", $"rm -rf {home}/small-cli/small && mkdir -p {home}/small-cli");
                    return sftp.Batch($"put -r {small} small-cli/");
                }), overhead);
        }

        if (phase is "all" or "big")
        {
            Report($"upload {size >> 20} MB", await TimesAsync(CopyRounds, async () =>
                {
                    server.Exec("rm", "-f", $"{home}/up/big.bin");
                    return await CopyAsync(catalog, width, VfsPath.Local(big), Remote(home + "/up"), 1, failures).ConfigureAwait(false);
                }).ConfigureAwait(false),
                Times(CopyRounds, () =>
                {
                    server.Exec("rm", "-f", $"{home}/cli.bin");
                    return sftp.Batch($"put {big} cli.bin");
                }), overhead);

            string down = Path.Combine(work, "down");
            Report($"download {size >> 20} MB", await TimesAsync(CopyRounds, async () =>
                {
                    File.Delete(Path.Combine(down, "big.bin"));
                    return await CopyAsync(catalog, width, Remote(home + "/up/big.bin"), VfsPath.Local(down), 1, failures).ConfigureAwait(false);
                }).ConfigureAwait(false),
                Times(CopyRounds, () =>
                {
                    File.Delete(Path.Combine(down, "cli.bin"));
                    return sftp.Batch($"get cli.bin {down}/cli.bin");
                }), overhead);

            if (new FileInfo(Path.Combine(down, "big.bin")).Length != size || new FileInfo(Path.Combine(down, "cli.bin")).Length != size)
            {
                failures.Add($"{Name}: a downloaded copy has the wrong size");
            }
        }

        return failures;
    }

    /// <summary>Which SFTP requests each operation sends, from the server's log: one small upload, one link listing.</summary>
    private static async Task TraceAsync(SshTestServer server, ModuleCatalog catalog, SftpFileSystem provider, Func<string, VfsPath> Remote, string small, string home)
    {
        _ = await provider.StatAsync(Remote(home), CancellationToken.None).ConfigureAwait(false);
        int before = server.SftpRequests().Count;
        List<string> failures = [];
        await CopyAsync(catalog, null, VfsPath.Local(Path.Combine(small, "s000.bin")), Remote(home + "/up"), 1, failures).ConfigureAwait(false);
        IReadOnlyList<string> after = server.SftpRequests();
        Console.WriteLine($"upload of one 4 KB file: {after.Count - before} requests");
        foreach (string request in after.Skip(before))
        {
            Console.WriteLine("  " + request);
        }

        server.Exec("sh", "-c", $"cd {home} && mkdir three && cd three && for i in 1 2 3; do ln -s ../target.txt l$i; done");
        before = after.Count;
        await ListAsync(provider, Remote(home + "/three"), 3, failures).ConfigureAwait(false);
        after = server.SftpRequests();
        Console.WriteLine($"listing 3 links: {after.Count - before} requests");
        foreach (string request in after.Skip(before))
        {
            Console.WriteLine("  " + request);
        }

        Console.WriteLine(string.Join("\n", failures));
    }

    private static void Report(string what, double[] engine, double[] cli, double overhead)
    {
        double e = Median(engine);
        double c = Math.Max(1, Median(cli) - overhead);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"  {what,-26} engine {e,8:F0} ms   sftp CLI {c,8:F0} ms net   engine/CLI {e / c,6:F2}x   (engine {Join(engine)}; CLI raw {Join(cli)})"));
    }

    private static async Task<double> ListAsync(SftpFileSystem provider, VfsPath path, int expected, List<string> failures)
    {
        long start = Stopwatch.GetTimestamp();
        ListResult result = await provider.ListAsync(path, CancellationToken.None).ConfigureAwait(false);
        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (result.Value is Listed listed)
        {
            using DirectoryListing listing = listed.Listing;
            if (listing.Count != expected)
            {
                failures.Add($"{Name}: listed {listing.Count} entries in {path.Path}, expected {expected}");
            }
        }
        else
        {
            failures.Add($"{Name}: listing {path.Path} failed");
        }

        return elapsed;
    }

    private static async Task<double> CopyAsync(ModuleCatalog catalog, int? width, VfsPath source, VfsPath target, int expected, List<string> failures)
    {
        long start = Stopwatch.GetTimestamp();
        OperationReport report = await OperationRunner.RunAsync(new CopyRequest([source], target), catalog, new QuietObserver(), TimeProvider.System, CancellationToken.None, width).ConfigureAwait(false);
        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (report.End != OperationEnd.Completed || report.Done < expected || report.Failed.Count > 0 || report.Skipped.Count > 0)
        {
            failures.Add($"{Name}: copy of {source.Path} did not complete cleanly (end {report.End}, done {report.Done}, failed {report.Failed.Count})");
        }

        return elapsed;
    }

    private static async Task<double[]> TimesAsync(int rounds, Func<Task<double>> measure)
    {
        double[] times = new double[rounds];
        for (int i = 0; i < rounds; i++)
        {
            times[i] = await measure().ConfigureAwait(false);
        }

        return times;
    }

    private static double[] Times(int rounds, Func<double> measure)
    {
        double[] times = new double[rounds];
        for (int i = 0; i < rounds; i++)
        {
            times[i] = measure();
        }

        return times;
    }

    private static double Median(double[] values)
    {
        double[] sorted = [.. values.Order()];
        return sorted[sorted.Length / 2];
    }

    private static string Join(double[] values) => string.Join(", ", values.Select(v => v.ToString("F0", CultureInfo.InvariantCulture)));

    private static string? OptionText(string[] args, string name)
    {
        int at = Array.IndexOf(args, name);
        return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
    }

    private static int Option(string[] args, string name, int fallback)
    {
        int at = Array.IndexOf(args, name);
        return at >= 0 && at + 1 < args.Length && int.TryParse(args[at + 1], CultureInfo.InvariantCulture, out int value) ? value : fallback;
    }

    private static void WriteRandom(string path, long size)
    {
        using FileStream file = File.Create(path);
        byte[] chunk = new byte[1 << 20];
        for (long written = 0; written < size; written += chunk.Length)
        {
            RandomNumberGenerator.Fill(chunk);
            file.Write(chunk, 0, (int)Math.Min(chunk.Length, size - written));
        }
    }

    private static void Run(string file, string[] arguments)
    {
        var start = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        process.WaitForExit();
    }

    private sealed class QuietObserver : IOperationObserver
    {
        public void Progress(in OperationProgress progress)
        {
        }

        public ValueTask<ConflictAnswer> ConflictAsync(EntrySnapshot existing, EntrySnapshot incoming, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The benchmark removes every target first: a conflict is a setup bug.");
    }
}
