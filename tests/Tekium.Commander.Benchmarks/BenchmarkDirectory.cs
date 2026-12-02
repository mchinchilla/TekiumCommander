namespace Tekium.Commander.Benchmarks;

/// <summary>
/// A directory with <see cref="EntryCount"/> files and realistic names (8–60 characters). Created once and reused
/// across runs; set TEKIUM_BENCH_DIR to point at an existing one.
/// </summary>
internal static class BenchmarkDirectory
{
    public const int EntryCount = 100_000;

    private static readonly string[] Words =
        ["informe", "factura", "proyecto", "backup", "foto", "img", "dsc", "video", "notas", "datos", "cliente", "final", "version", "borrador", "config"];

    private static readonly string[] Extensions = [".txt", ".pdf", ".jpg", ".cs", ".json", ".png", ".log", ".md", ""];

    public static string Ensure()
    {
        string path = Environment.GetEnvironmentVariable("TEKIUM_BENCH_DIR")
            ?? Path.Combine(Path.GetTempPath(), "tekium-bench-100k");
        Directory.CreateDirectory(path);
        if (Directory.EnumerateFileSystemEntries(path).Take(EntryCount + 1).Count() == EntryCount)
        {
            return path;
        }

        Console.WriteLine($"bench: creating {EntryCount} files in {path} ...");
        for (int i = 0; i < EntryCount; i++)
        {
            // Deterministic spread (multiplicative hashing): same directory on every machine, no RNG needed.
            uint h = (uint)i * 2654435761u;
            string stem = $"{Words[h % (uint)Words.Length]}_{Words[(h >> 8) % (uint)Words.Length]}_{i:D6}";
            int length = 8 + (int)((h >> 16) % 52);
            string name = stem[..Math.Min(stem.Length, length)] + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + Extensions[(h >> 24) % (uint)Extensions.Length];
            File.WriteAllBytes(Path.Combine(path, name), []);
        }

        return path;
    }
}
