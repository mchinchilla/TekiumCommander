using System.Globalization;
using Tekium.Commander.Core.Listing;

namespace Tekium.Commander.Core.Transfers;

/// <summary>
/// Alternative names for an incoming entry whose name is taken: "report.txt" becomes "report (2).txt". The number goes
/// before the extension so the file keeps opening with the same application; ".tar.*" counts as one extension.
/// </summary>
public static class ConflictNames
{
    /// <summary>The <paramref name="attempt"/>-th alternative to <paramref name="name"/>.</summary>
    /// <param name="name">The taken name.</param>
    /// <param name="attempt">2 for the first alternative, then 3, 4...</param>
    /// <param name="isDirectory">Folders have no extension: the number goes at the end.</param>
    /// <returns>The alternative name.</returns>
    public static string Alternative(string name, int attempt, bool isDirectory = false)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 2);

        int split = isDirectory ? name.Length : ExtensionStart(name);
        return string.Create(CultureInfo.InvariantCulture, $"{name.AsSpan(0, split)} ({attempt}){name.AsSpan(split)}");
    }

    private static int ExtensionStart(string name)
    {
        int start = FileNameExtension.Start(name);
        return start < 0 ? name.Length : start;
    }
}
