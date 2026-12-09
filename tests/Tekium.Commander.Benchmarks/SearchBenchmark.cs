using System.Diagnostics;
using System.Globalization;
using System.Text;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Search;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Operations.Search;

namespace Tekium.Commander.Benchmarks;

/// <summary>
/// Find files (docs/adr/0059) against the system's own tools on the same tree: by name against <c>find -name</c>,
/// by text against <c>grep -rlF</c>. Hand-timed like Copy1GB: warm-up, then rounds alternating who goes first, each
/// validated (same count of results as the tool) before it counts; ratio of the medians. The tree is generated once
/// (200 000 files in 4 200 folders) or given with <c>--root</c>, which measures names only, unasserted.
/// </summary>
internal static class SearchBenchmark
{
    public const string Name = "Search";

    private const int Rounds = 7;
    private const int TopFolders = 200;
    private const int SubFolders = 20;
    private const int FilesPerFolder = 50;
    private const string Needle = "tekium-needle-7f3a";

    /// <summary>Folders listed at once; 0 for the engine's own choice (<c>--width</c>, to study it).</summary>
    private static int Width { get; set; }

    private static bool Optimized =>
        typeof(SearchBenchmark).Assembly.GetCustomAttributes(typeof(DebuggableAttribute), false) is not [DebuggableAttribute { IsJITOptimizerDisabled: true }];

    /// <returns>Failures; empty when within budget.</returns>
    public static async Task<List<string>> RunAsync(string[] args, bool quick)
    {
        List<string> failures = [];
        if (!Optimized)
        {
            failures.Add($"{Name}: not measured, Debug build (run with -c Release)");
            return failures;
        }

        if (OperatingSystem.IsWindows())
        {
            failures.Add($"{Name}: not measured, no find or grep on Windows");
            return failures;
        }

        int widthAt = Array.IndexOf(args, "--width");
        Width = widthAt >= 0 && widthAt + 1 < args.Length ? int.Parse(args[widthAt + 1], CultureInfo.InvariantCulture) : 0;
        int at = Array.IndexOf(args, "--root");
        string? given = at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
        string root = given ?? EnsureTree();
        var provider = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs());
        int rounds = quick ? 1 : Rounds;

        NameMatcher names = ((NameMatcherReady)NameMatcher.Create(given is null ? "*.log" : "*.json", regex: false).Value!).Matcher;
        string findPattern = given is null ? "*.log" : "*.json";
        (double engine, double find) = await CompareAsync(
            "names", rounds,
            () => EngineAsync(provider, root, new SearchQuery(names, null, false, -1)),
            () => Tool("find", [root, "-name", findPattern], failures),
            failures).ConfigureAwait(false);
        double namesRatio = find / engine;
        Console.WriteLine($"budget: {Name} names engine median {engine:F0} ms, find median {find:F0} ms; find/engine {namesRatio:F2}× (budget ≥ {Budgets.SearchNamesVersusFind:F2}×) on {root}");
        if (given is not null)
        {
            Console.WriteLine($"  {Name}: --root {root}: names only, not asserted");
            return failures;
        }

        ContentMatcher text = ((ContentMatcherReady)ContentMatcher.Create(new ContentQuery(Needle, true, false, false, SearchEncodings.Utf8)).Value!).Matcher;
        (double engineText, double grep) = await CompareAsync(
            "text", rounds,
            () => EngineAsync(provider, root, new SearchQuery(((NameMatcherReady)NameMatcher.Create(string.Empty, false).Value!).Matcher, text, false, -1)),
            () => Tool("grep", ["-rlF", Needle, root], failures),
            failures).ConfigureAwait(false);
        double textRatio = grep / engineText;
        Console.WriteLine($"budget: {Name} text engine median {engineText:F0} ms, grep -rlF median {grep:F0} ms; grep/engine {textRatio:F2}× (budget ≥ {Budgets.SearchTextVersusGrep:F2}×)");
        if (quick)
        {
            Console.WriteLine($"  {Name}: --quick ({rounds} round), not asserted");
            return failures;
        }

        // Measured on macOS only: GNU find and grep on Linux are other baselines, with no number behind a budget yet.
        if (!OperatingSystem.IsMacOS())
        {
            Console.WriteLine($"  {Name}: reported, asserted on macOS only ({RuntimeInformationText()})");
            return failures;
        }

        if (namesRatio < Budgets.SearchNamesVersusFind)
        {
            failures.Add($"{Name} names at {namesRatio:F2}× find < {Budgets.SearchNamesVersusFind:F2}×");
        }

        if (textRatio < Budgets.SearchTextVersusGrep)
        {
            failures.Add($"{Name} text at {textRatio:F2}× grep < {Budgets.SearchTextVersusGrep:F2}×");
        }

        return failures;
    }

    /// <summary>Warm-up of both, the counts compared, then rounds alternating who goes first.</summary>
    private static async Task<(double Engine, double Tool)> CompareAsync(
        string what, int rounds, Func<Task<(double Ms, int Count)>> engine, Func<(double Ms, int Count)> tool, List<string> failures)
    {
        // The first of each, before anything else touches the tree: the "first visit" state when the run starts cold.
        (double engineFirst, int engineCount) = await engine().ConfigureAwait(false);
        (double toolFirst, int toolCount) = tool();
        Console.WriteLine($"  {what} first run (untimed for the budget): engine {engineFirst:F0} ms, then tool {toolFirst:F0} ms");
        if (engineCount != toolCount)
        {
            failures.Add($"{Name} {what}: the engine found {engineCount}, the tool {toolCount}");
        }

        var engineMs = new double[rounds];
        var toolMs = new double[rounds];
        for (int round = 0; round < rounds; round++)
        {
            if (round % 2 == 0)
            {
                engineMs[round] = (await engine().ConfigureAwait(false)).Ms;
                toolMs[round] = tool().Ms;
            }
            else
            {
                toolMs[round] = tool().Ms;
                engineMs[round] = (await engine().ConfigureAwait(false)).Ms;
            }
        }

        Console.WriteLine($"  {what} engine ms: {Join(engineMs)}; tool ms: {Join(toolMs)}; found {engineCount}");
        return (Median(engineMs), Median(toolMs));
    }

    private static async Task<(double Ms, int Count)> EngineAsync(LocalFileSystemProvider provider, string root, SearchQuery query)
    {
        var sink = new Counted();
        long start = Stopwatch.GetTimestamp();
        await FileSearch.RunAsync(provider, VfsPath.Local(root), query, sink, new SearchProgress(), CancellationToken.None, Width).ConfigureAwait(false);
        return (Stopwatch.GetElapsedTime(start).TotalMilliseconds, sink.Count);
    }

    /// <summary>The tool run to the end, its output lines counted; the time includes starting the process (~1–2 ms).</summary>
    private static (double Ms, int Count) Tool(string tool, string[] arguments, List<string> failures)
    {
        var info = new ProcessStartInfo(tool) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        long start = Stopwatch.GetTimestamp();
        using Process process = Process.Start(info)!;
        int lines = 0;
        while (process.StandardOutput.ReadLine() is not null)
        {
            lines++;
        }

        process.StandardError.ReadToEnd();
        process.WaitForExit();
        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        // grep exits 1 when nothing matched; find exits 1 when some folder could not be read. Neither is a failure here.
        if (process.ExitCode > 1)
        {
            failures.Add($"{Name}: {tool} exited with {process.ExitCode}");
        }

        return (elapsed, lines);
    }

    /// <summary>The generated tree, made once and kept in the temporary folder (TEKIUM_SEARCH_DIR to move it).</summary>
    private static string EnsureTree()
    {
        string root = Environment.GetEnvironmentVariable("TEKIUM_SEARCH_DIR") ?? Path.Combine(Path.GetTempPath(), "tekium-bench-search");
        string done = Path.Combine(root, ".complete");
        if (File.Exists(done))
        {
            return root;
        }

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        Console.WriteLine($"  {Name}: generating {TopFolders * SubFolders * FilesPerFolder:N0} files in {root}…");
        var filler = new StringBuilder();
        for (int i = 0; i < 12; i++)
        {
            filler.Append("lorem ipsum dolor sit amet, consectetur adipiscing elit sed do eiusmod tempor\n");
        }

        byte[] plain = Encoding.UTF8.GetBytes(filler.ToString());
        byte[] marked = Encoding.UTF8.GetBytes(filler + Needle + "\n");
        Parallel.For(0, TopFolders, top =>
        {
            for (int sub = 0; sub < SubFolders; sub++)
            {
                string folder = Path.Combine(root, "t" + top.ToString(CultureInfo.InvariantCulture), "s" + sub.ToString(CultureInfo.InvariantCulture));
                Directory.CreateDirectory(folder);
                for (int file = 0; file < FilesPerFolder; file++)
                {
                    string extension = file % 10 == 0 ? ".log" : file % 3 == 0 ? ".cs" : ".txt";
                    // One file in 97 holds the needle, somewhere near its end.
                    bool hit = (top * 1000 + sub * 50 + file) % 97 == 0;
                    File.WriteAllBytes(Path.Combine(folder, "f" + file.ToString(CultureInfo.InvariantCulture) + extension), hit ? marked : plain);
                }
            }
        });
        File.WriteAllText(done, string.Empty);
        return root;
    }

    private static string RuntimeInformationText() => System.Runtime.InteropServices.RuntimeInformation.OSDescription;

    private static double Median(double[] values)
    {
        double[] sorted = [.. values.Order()];
        return sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[(sorted.Length / 2) - 1] + sorted[sorted.Length / 2]) / 2;
    }

    private static string Join(double[] values) => string.Join(", ", values.Select(v => v.ToString("F0", CultureInfo.InvariantCulture)));

    private sealed class Counted : ISearchSink
    {
        private int _count;

        public int Count => _count;

        public void Found(VfsPath path, bool isDirectory) => Interlocked.Increment(ref _count);
    }
}
