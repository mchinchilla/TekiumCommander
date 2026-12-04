using System.Globalization;
using System.Text;

namespace Tekium.Commander.Plugin.XlsxViewer;

/// <summary>
/// The number formats a workbook names by id without writing them out (ECMA-376 §18.8.30). The short date, the
/// date-time and the currency ones follow the user's system, as in a spreadsheet: they are written in its culture.
/// </summary>
internal static class BuiltInFormats
{
    public static string Code(int id, CultureInfo culture)
    {
        string currency = culture.NumberFormat.CurrencySymbol;
        return id switch
        {
            1 => "0",
            2 => "0.00",
            3 => "#,##0",
            4 => "#,##0.00",
            5 => $"\"{currency}\"#,##0_);(\"{currency}\"#,##0)",
            6 => $"\"{currency}\"#,##0_);[Red](\"{currency}\"#,##0)",
            7 => $"\"{currency}\"#,##0.00_);(\"{currency}\"#,##0.00)",
            8 => $"\"{currency}\"#,##0.00_);[Red](\"{currency}\"#,##0.00)",
            9 => "0%",
            10 => "0.00%",
            11 => "0.00E+00",
            12 => "# ?/?",
            13 => "# ??/??",
            14 => ShortDate(culture),
            15 => "d-mmm-yy",
            16 => "d-mmm",
            17 => "mmm-yy",
            18 => "h:mm AM/PM",
            19 => "h:mm:ss AM/PM",
            20 => "h:mm",
            21 => "h:mm:ss",
            22 => ShortDate(culture) + " h:mm",
            37 => "#,##0 ;(#,##0)",
            38 => "#,##0 ;[Red](#,##0)",
            39 => "#,##0.00;(#,##0.00)",
            40 => "#,##0.00;[Red](#,##0.00)",
            45 => "mm:ss",
            46 => "[h]:mm:ss",
            47 => "mmss.0",
            48 => "##0.0E+0",
            49 => "@",
            // East Asian date formats (27-36, 50-58): the short date is the closest the user's culture has.
            >= 27 and <= 36 or >= 50 and <= 58 => ShortDate(culture),
            _ => "General",
        };
    }

    /// <summary>The culture's short date pattern as a format code.</summary>
    internal static string ShortDate(CultureInfo culture)
    {
        string pattern = culture.DateTimeFormat.ShortDatePattern;
        var code = new StringBuilder(pattern.Length);
        for (int i = 0; i < pattern.Length; i++)
        {
            char c = pattern[i];
            switch (c)
            {
                case 'd' or 'y':
                    code.Append(c);
                    break;
                case 'M':
                    code.Append('m');
                    break;
                case '\'' or '"':
                    int close = pattern.IndexOf(c, i + 1, StringComparison.Ordinal);
                    int stop = close < 0 ? pattern.Length : close;
                    code.Append('"').Append(pattern, i + 1, stop - i - 1).Append('"');
                    i = stop;
                    break;
                case 'g':
                    break;
                default:
                    code.Append('\\').Append(c);
                    break;
            }
        }

        return code.ToString();
    }
}
