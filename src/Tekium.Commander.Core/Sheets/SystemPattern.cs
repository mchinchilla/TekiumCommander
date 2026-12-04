using System.Text;

namespace Tekium.Commander.Core.Sheets;

/// <summary>
/// A .NET date or time pattern written as a number format code: how the system's long date (<c>[$-F800]</c>) and
/// long time (<c>[$-F400]</c>) take the user's own.
/// </summary>
internal static class SystemPattern
{
    public static string ToFormatCode(string pattern)
    {
        var code = new StringBuilder(pattern.Length + 8);
        for (int i = 0; i < pattern.Length; i++)
        {
            char c = pattern[i];
            switch (c)
            {
                case 'd' or 'y' or 'h' or 'm' or 's':
                    code.Append(c);
                    break;
                case 'M':
                    code.Append('m');
                    break;
                case 'H':
                    code.Append('h');
                    break;
                case 't':
                    while (i + 1 < pattern.Length && pattern[i + 1] == 't')
                    {
                        i++;
                    }

                    code.Append("AM/PM");
                    break;
                case 'g' or 'f' or 'F' or 'z' or 'K':
                    break;   // era, fractions, offsets: not in a number format
                case '\'' or '"':
                    int close = pattern.IndexOf(c, i + 1, StringComparison.Ordinal);
                    int stop = close < 0 ? pattern.Length : close;
                    code.Append('"').Append(pattern, i + 1, stop - i - 1).Append('"');
                    i = stop;
                    break;
                case '\\':
                    if (i + 1 < pattern.Length)
                    {
                        code.Append('\\').Append(pattern[++i]);
                    }

                    break;
                default:
                    code.Append('\\').Append(c);
                    break;
            }
        }

        return code.ToString();
    }
}
