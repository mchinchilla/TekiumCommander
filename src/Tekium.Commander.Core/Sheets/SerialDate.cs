namespace Tekium.Commander.Core.Sheets;

/// <summary>
/// A date serial taken apart: days since the workbook's epoch, and the time of day. In the 1900 system day 60 is
/// 1900-02-29, a day that never was: Lotus 1-2-3 counted it, and spreadsheets keep it so old serials mean the same day.
/// </summary>
internal readonly record struct SerialDate(int Year, int Month, int Day, int DayOfWeek, long Milliseconds, long TotalMilliseconds)
{
    /// <summary>The last serial that is a date: 9999-12-31 in the 1900 system.</summary>
    private const double MaxSerial1900 = 2958465;

    /// <summary>Days between the two systems' day 0.</summary>
    private const int Days1904 = 1462;

    /// <param name="serial">Days, with the time of day as the fraction.</param>
    /// <param name="date1904">Whether day 0 is 1904-01-01.</param>
    /// <param name="unit">What the time is rounded to, in milliseconds: 1000 unless fractions of a second are shown.</param>
    public static SerialDate? From(double serial, bool date1904, long unit)
    {
        double max = date1904 ? MaxSerial1900 - Days1904 : MaxSerial1900;
        if (serial < 0 || serial >= max + 1 || double.IsNaN(serial))
        {
            return null;
        }

        long total = (long)Math.Round(serial * 86_400_000 / unit, MidpointRounding.AwayFromZero) * unit;
        int days = (int)(total / 86_400_000);
        long milliseconds = total % 86_400_000;
        if (days > max)
        {
            return null;
        }

        if (date1904)
        {
            DateOnly date = new DateOnly(1904, 1, 1).AddDays(days);
            return new SerialDate(date.Year, date.Month, date.Day, (int)date.DayOfWeek, milliseconds, total);
        }

        // Before 1900-03-01 the weekdays follow the serials, as the spreadsheets that kept the false leap day show them.
        int weekday = (days + 6) % 7;
        return days switch
        {
            0 => new SerialDate(1900, 1, 0, weekday, milliseconds, total),
            60 => new SerialDate(1900, 2, 29, weekday, milliseconds, total),
            < 60 => FromDate(new DateOnly(1899, 12, 31).AddDays(days), weekday, milliseconds, total),
            _ => FromDate(new DateOnly(1899, 12, 30).AddDays(days), weekday, milliseconds, total),
        };
    }

    private static SerialDate FromDate(DateOnly date, int weekday, long milliseconds, long total) =>
        new(date.Year, date.Month, date.Day, weekday, milliseconds, total);
}
