using System.Globalization;

namespace Tekium.Commander.Core.Updates;

/// <summary>
/// When the automatic update check runs (docs/adr/0032): at most once a day however often the app starts, and the
/// time of the last one in a fixed, culture-free form (round-trip "o").
/// </summary>
internal static class UpdateSchedule
{
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    /// <summary>A last check in the future (clock moved back, file copied) counts as due: waiting could mean never.</summary>
    public static bool IsDue(DateTimeOffset? lastCheck, DateTimeOffset now) =>
        lastCheck is not { } last || last > now || now - last >= Interval;

    public static string Format(DateTimeOffset time) => time.ToString("o", CultureInfo.InvariantCulture);

    public static bool TryParse(string text, out DateTimeOffset time) =>
        DateTimeOffset.TryParseExact(text, "o", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
}
