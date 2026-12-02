using Tekium.Commander.App.Localization;

namespace Tekium.Commander.App.Tests.Localization;

/// <summary>The real lang/ directory of the repository, found by walking up from the test binaries.</summary>
internal static class RepositoryCatalogs
{
    public static string Directory { get; } = Find();

    public static LanguageCatalogs Open() => new(Directory);

    private static string Find()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory); current is not null; current = current.Parent)
        {
            string candidate = Path.Join(current.FullName, "lang");
            if (File.Exists(Path.Join(candidate, "en.po")))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("lang/en.po not found above " + AppContext.BaseDirectory);
    }
}
