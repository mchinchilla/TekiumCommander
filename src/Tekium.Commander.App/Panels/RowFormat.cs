using System.Globalization;
using Tekium.Commander.App.Localization;
using Tekium.Commander.Operations;

namespace Tekium.Commander.App.Panels;

/// <summary>
/// How rows are written and ordered. Numbers, dates and name collation follow the OS regional format, not the UI
/// language, as Finder and Explorer do: switching language never re-sorts a panel (docs/adr/0009).
/// Sizes use the OS convention: 1024-based on Windows, 1000-based on macOS and Linux desktops.
/// </summary>
internal sealed class RowFormat(Strings strings, CultureInfo culture)
{
    private static readonly long UnitBase = OperatingSystem.IsWindows() ? 1024 : 1000;

    public Strings Strings { get; } = strings;

    public CultureInfo Culture { get; } = culture;

    public CompareInfo Collation => Culture.CompareInfo;

    public string Size(long bytes)
    {
        if (bytes < UnitBase)
        {
            return Strings.SizeBytes(bytes);
        }

        double value = bytes;
        int unit = 0;
        while (value >= UnitBase && unit < 4)
        {
            value /= UnitBase;
            unit++;
        }

        string number = value.ToString(value < 10 ? "N1" : "N0", Culture);
        return unit switch
        {
            1 => Strings.SizeKilobytes(number),
            2 => Strings.SizeMegabytes(number),
            3 => Strings.SizeGigabytes(number),
            _ => Strings.SizeTerabytes(number),
        };
    }

    /// <summary>A folder measured with Space (docs/adr/0057); a lower bound, marked as such, when a subfolder was unreadable.</summary>
    public string FolderSize(FolderSize size) => size.IsComplete ? Size(size.Bytes) : Strings.SizeAtLeast(Size(size.Bytes));

    public string Date(DateTime utc) => utc.ToLocalTime().ToString("g", Culture);
}
