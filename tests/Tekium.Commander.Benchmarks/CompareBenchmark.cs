using System.Diagnostics;
using Tekium.Commander.Abstractions;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Operations.Comparing;

namespace Tekium.Commander.Benchmarks;

/// <summary>
/// Compare by content (docs/adr/0062) against <c>cmp</c> on two equal 1 GB files, both in the page cache: the best
/// case, where only the reading and the comparing count. Informative, no budget. Hand-timed like Copy1GB: a few rounds
/// alternating who goes first, each checked (an answer that is wrong could be fast).
/// </summary>
internal static class CompareBenchmark
{
    public const string Name = "Compare1GB";

    private const long Size = 1L << 30;
    private const int Rounds = 5;

    private static bool Optimized =>
        typeof(CompareBenchmark).Assembly.GetCustomAttributes(typeof(DebuggableAttribute), false) is not [DebuggableAttribute { IsJITOptimizerDisabled: true }];

    /// <returns>Failures: a wrong answer, never a slow one.</returns>
    public static async Task<List<string>> RunAsync(bool quick)
    {
        List<string> failures = [];
        if (!Optimized)
        {
            failures.Add($"{Name}: not measured, Debug build (run with -c Release)");
            return failures;
        }

        if (OperatingSystem.IsWindows())
        {
            failures.Add($"{Name}: not measured, no cmp on Windows");
            return failures;
        }

        string directory = Path.Combine(Path.GetTempPath(), "tekium-bench-compare");
        Directory.CreateDirectory(directory);
        string left = Path.Combine(directory, "left.bin");
        string right = Path.Combine(directory, "right.bin");
        if (!Ready(left) || !Ready(right))
        {
            long free = new DriveInfo(directory).AvailableFreeSpace;
            if (free < (2 * Size) + (1L << 30))
            {
                failures.Add($"{Name}: not measured, {free / (1 << 20)} MB free in {directory}");
                return failures;
            }

            // Both written, never copied: a copy on APFS can be a clone, sharing its blocks with the original.
            Write(left);
            Write(right);
        }

        var provider = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs());
        string cmp = OperatingSystem.IsLinux() ? "cmp" : "/usr/bin/cmp";

        // Warm-up, untimed: both files read once into the page cache, the JIT, the cmp binary.
        await EngineAsync(provider, left, right, failures).ConfigureAwait(false);
        Native(cmp, left, right, failures);
        if (failures.Count > 0)
        {
            return failures;
        }

        int rounds = quick ? 1 : Rounds;
        var engine = new double[rounds];
        var native = new double[rounds];
        for (int round = 0; round < rounds; round++)
        {
            if (round % 2 == 0)
            {
                engine[round] = await EngineAsync(provider, left, right, failures).ConfigureAwait(false);
                native[round] = Native(cmp, left, right, failures);
            }
            else
            {
                native[round] = Native(cmp, left, right, failures);
                engine[round] = await EngineAsync(provider, left, right, failures).ConfigureAwait(false);
            }
        }

        double engineMedian = Median(engine);
        double nativeMedian = Median(native);
        Console.WriteLine($"info: {Name} engine median {engineMedian:F0} ms ({Size / engineMedian / 1e6:F2} GB/s), " +
            $"cmp median {nativeMedian:F0} ms ({Size / nativeMedian / 1e6:F2} GB/s); engine at {nativeMedian / engineMedian * 100:F0} % of cmp's speed " +
            $"(both files cached; reported, no budget)");
        return failures;
    }

    private static async Task<double> EngineAsync(LocalFileSystemProvider provider, string left, string right, List<string> failures)
    {
        long start = Stopwatch.GetTimestamp();
        ContentComparison result = await ContentComparer.CompareAsync(provider, VfsPath.Local(left), provider, VfsPath.Local(right), null, CancellationToken.None).ConfigureAwait(false);
        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (result.Value is not SameContent { Length: Size })
        {
            failures.Add($"{Name}: the engine answered {result.Value} for two equal files");
        }

        return elapsed;
    }

    private static double Native(string cmp, string left, string right, List<string> failures)
    {
        var info = new ProcessStartInfo(cmp) { UseShellExecute = false };
        info.ArgumentList.Add(left);
        info.ArgumentList.Add(right);
        long start = Stopwatch.GetTimestamp();
        using Process process = Process.Start(info)!;
        process.WaitForExit();
        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (process.ExitCode != 0)
        {
            failures.Add($"{Name}: cmp exited with {process.ExitCode} for two equal files");
        }

        return elapsed;
    }

    private static bool Ready(string path) => File.Exists(path) && new FileInfo(path).Length == Size;

    /// <summary>Bytes that do not repeat in short runs, as Copy1GB writes them: xorshift64, the same everywhere.</summary>
    private static void Write(string path)
    {
        Console.WriteLine($"bench: writing {Size >> 20} MB to {path} ...");
        byte[] block = new byte[1 << 20];
        ulong state = 0x9E3779B97F4A7C15;
        using FileStream stream = File.Create(path);
        for (long written = 0; written < Size; written += block.Length)
        {
            for (int i = 0; i < block.Length; i += 8)
            {
                state ^= state << 13;
                state ^= state >> 7;
                state ^= state << 17;
                BitConverter.TryWriteBytes(block.AsSpan(i), state);
            }

            stream.Write(block);
        }
    }

    private static double Median(double[] values)
    {
        double[] sorted = [.. values];
        Array.Sort(sorted);
        return sorted[sorted.Length / 2];
    }
}
