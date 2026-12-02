namespace Tekium.Commander.Architecture.Tests;

/// <summary>Locates the repository root and its projects from the test's output directory.</summary>
internal static class Repository
{
    private const string SolutionFile = "TekiumCommander.slnx";

    public static string Root { get; } = FindRoot();

    public static ProjectFile Source(string name) =>
        ProjectFile.Load(Path.Combine(Root, "src", name, name + ".csproj"));

    /// <summary>Every project under <c>src/</c>.</summary>
    public static ProjectFile[] AllSources() =>
        [.. Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.csproj", SearchOption.AllDirectories).Select(ProjectFile.Load)];

    /// <summary>Every project under <c>plugins/</c>. Empty until M4.</summary>
    public static ProjectFile[] Plugins()
    {
        string directory = Path.Combine(Root, "plugins");
        if (!Directory.Exists(directory))
        {
            return [];
        }

        return [.. Directory.EnumerateFiles(directory, "*.csproj", SearchOption.AllDirectories).Select(ProjectFile.Load)];
    }


    private static string FindRoot()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory); current is not null; current = current.Parent)
        {
            if (File.Exists(Path.Combine(current.FullName, SolutionFile)))
            {
                return current.FullName;
            }
        }

        throw new InvalidOperationException($"{SolutionFile} not found above {AppContext.BaseDirectory}.");
    }
}
