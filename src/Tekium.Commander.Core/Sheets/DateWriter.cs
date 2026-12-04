using System.Globalization;
using System.Text;

namespace Tekium.Commander.Core.Sheets;

/// <summary>Writes a date serial with a date or time section, in the user's month and day names.</summary>
internal static class DateWriter
{
    /// <summary>What a cell shows when its value is no date: before day 0 or past 9999.</summary>
    internal const string OutOfRange = "#######";

    public static string Write(FormatSection section, double serial, bool date1904, CultureInfo culture)
    {
        int fraction = 0;
        bool twelveHour = false;
        foreach (FormatToken token in section.Tokens)
        {
            fraction = token.Kind == FormatTokenKind.SecondFraction ? token.Count : fraction;
            twelveHour |= token.Kind is FormatTokenKind.AmPm or FormatTokenKind.AP;
        }

        long unit = fraction switch
        {
            0 => 1000,
            1 => 100,
            2 => 10,
            _ => 1,
        };
        if (SerialDate.From(serial, date1904, unit) is not { } date)
        {
            return OutOfRange;
        }

        DateTimeFormatInfo names = culture.DateTimeFormat;
        long ms = date.Milliseconds;
        int hour = (int)(ms / 3_600_000);
        int minute = (int)(ms / 60_000 % 60);
        int second = (int)(ms / 1000 % 60);
        bool elapsed = false;
        var text = new StringBuilder(16);
        foreach (FormatToken token in section.Tokens)
        {
            switch (token.Kind)
            {
                case FormatTokenKind.Year:
                    text.Append(token.Count <= 2
                        ? (date.Year % 100).ToString("00", CultureInfo.InvariantCulture)
                        : date.Year.ToString("0000", CultureInfo.InvariantCulture));
                    break;
                case FormatTokenKind.Month:
                    text.Append(token.Count switch
                    {
                        1 => date.Month.ToString(CultureInfo.InvariantCulture),
                        2 => date.Month.ToString("00", CultureInfo.InvariantCulture),
                        3 => names.AbbreviatedMonthNames[date.Month - 1],
                        5 => names.MonthNames[date.Month - 1][..1],
                        _ => names.MonthNames[date.Month - 1],
                    });
                    break;
                case FormatTokenKind.Day:
                    text.Append(token.Count switch
                    {
                        1 => date.Day.ToString(CultureInfo.InvariantCulture),
                        2 => date.Day.ToString("00", CultureInfo.InvariantCulture),
                        3 => names.AbbreviatedDayNames[date.DayOfWeek],
                        _ => names.DayNames[date.DayOfWeek],
                    });
                    break;
                case FormatTokenKind.Hour:
                    int shown = twelveHour ? (hour % 12 == 0 ? 12 : hour % 12) : hour;
                    text.Append(shown.ToString(token.Count >= 2 ? "00" : "0", CultureInfo.InvariantCulture));
                    break;
                case FormatTokenKind.Minute:
                    text.Append(minute.ToString(token.Count >= 2 ? "00" : "0", CultureInfo.InvariantCulture));
                    break;
                case FormatTokenKind.Second:
                    text.Append(second.ToString(token.Count >= 2 ? "00" : "0", CultureInfo.InvariantCulture));
                    break;
                case FormatTokenKind.SecondFraction:
                    long part = ms % 1000 / (long)Math.Pow(10, 3 - token.Count);
                    text.Append(culture.NumberFormat.NumberDecimalSeparator)
                        .Append(part.ToString(new string('0', token.Count), CultureInfo.InvariantCulture));
                    break;
                case FormatTokenKind.Elapsed:
                    // The largest unit counts everything; the ones after it count within it.
                    long total = date.TotalMilliseconds;
                    long value = token.Text switch
                    {
                        "h" => total / 3_600_000,
                        "m" => elapsed ? minute : total / 60_000,
                        _ => elapsed ? second : total / 1000,
                    };
                    elapsed = true;
                    text.Append(value.ToString(new string('0', token.Count), CultureInfo.InvariantCulture));
                    break;
                case FormatTokenKind.AmPm:
                    string designator = hour < 12 ? names.AMDesignator : names.PMDesignator;
                    text.Append(designator.Length > 0 ? designator : hour < 12 ? "AM" : "PM");
                    break;
                case FormatTokenKind.AP:
                    text.Append(hour < 12 ? token.Text[0] : token.Text[2]);
                    break;
                case FormatTokenKind.Literal:
                    text.Append(token.Text);
                    break;
                case FormatTokenKind.DecimalPoint:
                    text.Append(culture.NumberFormat.NumberDecimalSeparator);
                    break;
                case FormatTokenKind.Comma:
                    text.Append(culture.NumberFormat.NumberGroupSeparator);
                    break;
                case FormatTokenKind.Percent:
                    text.Append('%');
                    break;
                case FormatTokenKind.Slash:
                    text.Append('/');
                    break;
                case FormatTokenKind.Digit or FormatTokenKind.Exponent or FormatTokenKind.Text or FormatTokenKind.General:
                    break;   // a number's pieces in a date section: nothing to write
            }
        }

        return text.ToString();
    }
}
