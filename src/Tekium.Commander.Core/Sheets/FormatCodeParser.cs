using System.Globalization;
using System.Text;

namespace Tekium.Commander.Core.Sheets;

/// <summary>
/// Splits a number format code (ECMA-376 §18.8.31) into sections and tokens. A code is data from a file: whatever it
/// holds, this returns something to write with and never throws.
/// </summary>
internal static class FormatCodeParser
{
    private const int MaxSections = 4;

    public static List<FormatSection> Parse(string code, CultureInfo culture)
    {
        var sections = new List<FormatSection>(2);
        foreach (string section in Split(code))
        {
            if (sections.Count == MaxSections)
            {
                break;
            }

            sections.Add(ParseSection(section, culture));
        }

        return sections;
    }

    /// <summary>The sections, split at <c>;</c> outside quotes, brackets and escapes.</summary>
    private static List<string> Split(string code)
    {
        var parts = new List<string>(2);
        int start = 0;
        for (int i = 0; i < code.Length; i++)
        {
            switch (code[i])
            {
                case '"':
                    int close = code.IndexOf('"', i + 1, StringComparison.Ordinal);
                    i = close < 0 ? code.Length : close;
                    break;
                case '[':
                    int end = code.IndexOf(']', i + 1, StringComparison.Ordinal);
                    i = end < 0 ? code.Length : end;
                    break;
                case '\\' or '_' or '*':
                    i++;
                    break;
                case ';':
                    parts.Add(code[start..i]);
                    start = i + 1;
                    break;
            }
        }

        parts.Add(start <= code.Length ? code[start..] : string.Empty);
        return parts;
    }

    private static FormatSection ParseSection(string section, CultureInfo culture)
    {
        var tokens = new List<FormatToken>();
        uint? color = null;
        FormatCondition? condition = null;
        var literal = new StringBuilder();
        for (int i = 0; i < section.Length; i++)
        {
            char c = section[i];
            switch (c)
            {
                case '"':
                    int close = section.IndexOf('"', i + 1, StringComparison.Ordinal);
                    int stop = close < 0 ? section.Length : close;
                    literal.Append(section, i + 1, stop - i - 1);
                    i = stop;
                    continue;
                case '\\':
                    if (i + 1 < section.Length)
                    {
                        literal.Append(section[++i]);
                    }

                    continue;
                case '_':
                    i++;   // as wide as the next character: a space is close enough
                    literal.Append(' ');
                    continue;
                case '*':
                    i++;   // repeat to fill the cell: left out
                    continue;
            }

            if (c == '[')
            {
                int end = section.IndexOf(']', i + 1, StringComparison.Ordinal);
                if (end < 0)
                {
                    literal.Append(section, i, section.Length - i);
                    break;
                }

                string inside = section[(i + 1)..end];
                i = end;
                if (Bracket(inside, tokens, literal, culture, ref color, ref condition) is { } replacement)
                {
                    // The system's long date or time: the section is the user's pattern, whatever else it says.
                    FormatSection system = ParseSection(replacement, culture);
                    return new FormatSection(system.Tokens, color ?? system.Color, condition);
                }

                continue;
            }

            FormatToken? token = Token(section, ref i, tokens);
            if (token is { } found)
            {
                Flush(literal, tokens);
                tokens.Add(found);
            }
            else
            {
                literal.Append(c);
            }
        }

        Flush(literal, tokens);
        ResolveMinutes(tokens);
        ResolveSlashes(tokens);
        return new FormatSection(tokens, color, condition);
    }

    /// <summary>A token starting at <paramref name="i"/>, which it moves to the token's last character; null for a literal character.</summary>
    private static FormatToken? Token(string section, ref int i, List<FormatToken> tokens)
    {
        char c = section[i];
        switch (c)
        {
            case '0' or '#' or '?':
                return new FormatToken(FormatTokenKind.Digit, c.ToString());
            case '.':
                if (LastTimeIsSeconds(tokens) && i + 1 < section.Length && section[i + 1] == '0')
                {
                    int zeros = Run(section, i + 1, '0');
                    i += zeros;
                    return new FormatToken(FormatTokenKind.SecondFraction, string.Empty, Math.Min(zeros, 3));
                }

                return new FormatToken(FormatTokenKind.DecimalPoint, string.Empty);
            case ',':
                return new FormatToken(FormatTokenKind.Comma, string.Empty);
            case '%':
                return new FormatToken(FormatTokenKind.Percent, string.Empty);
            case '/':
                return new FormatToken(FormatTokenKind.Slash, string.Empty);
            case '@':
                return new FormatToken(FormatTokenKind.Text, string.Empty);
            case 'E' or 'e' when i + 1 < section.Length && section[i + 1] is '+' or '-':
                i++;
                return new FormatToken(FormatTokenKind.Exponent, section[i].ToString());
        }

        if (string.Compare(section, i, "General", 0, 7, StringComparison.OrdinalIgnoreCase) == 0)
        {
            i += 6;
            return new FormatToken(FormatTokenKind.General, string.Empty);
        }

        if (string.Compare(section, i, "AM/PM", 0, 5, StringComparison.OrdinalIgnoreCase) == 0)
        {
            i += 4;
            return new FormatToken(FormatTokenKind.AmPm, string.Empty);
        }

        if (string.Compare(section, i, "A/P", 0, 3, StringComparison.OrdinalIgnoreCase) == 0)
        {
            string letters = section.Substring(i, 3);
            i += 2;
            return new FormatToken(FormatTokenKind.AP, letters);
        }

        FormatTokenKind? kind = char.ToLowerInvariant(c) switch
        {
            'y' => FormatTokenKind.Year,
            'm' => FormatTokenKind.Month,
            'd' => FormatTokenKind.Day,
            'h' => FormatTokenKind.Hour,
            's' => FormatTokenKind.Second,
            _ => null,
        };
        if (kind is not { } dateKind)
        {
            return null;
        }

        int length = 1;
        while (i + length < section.Length && char.ToLowerInvariant(section[i + length]) == char.ToLowerInvariant(c))
        {
            length++;
        }

        i += length - 1;
        return new FormatToken(dateKind, string.Empty, length);
    }

    /// <summary>What a <c>[...]</c> says; the code to parse instead when it names the system's long date or time.</summary>
    private static string? Bracket(string inside, List<FormatToken> tokens, StringBuilder literal, CultureInfo culture, ref uint? color, ref FormatCondition? condition)
    {
        if (inside.Length == 0)
        {
            return null;
        }

        if (inside[0] == '$')
        {
            int dash = inside.IndexOf('-', StringComparison.Ordinal);
            string symbol = dash < 0 ? inside[1..] : inside[1..dash];
            string locale = dash < 0 ? string.Empty : inside[(dash + 1)..];
            if (locale.Equals("F800", StringComparison.OrdinalIgnoreCase))
            {
                return SystemPattern.ToFormatCode(culture.DateTimeFormat.LongDatePattern);
            }

            if (locale.Equals("F400", StringComparison.OrdinalIgnoreCase))
            {
                return SystemPattern.ToFormatCode(culture.DateTimeFormat.LongTimePattern);
            }

            literal.Append(symbol);
            return null;
        }

        if (inside[0] is '<' or '>' or '=')
        {
            int length = inside.Length > 1 && inside[1] is '=' or '>' ? 2 : 1;
            if (double.TryParse(inside.AsSpan(length), NumberStyles.Float, CultureInfo.InvariantCulture, out double operand))
            {
                condition = new FormatCondition(inside[..length], operand);
            }

            return null;
        }

        char unit = char.ToLowerInvariant(inside[0]);
        if (unit is 'h' or 'm' or 's' && inside.AsSpan().TrimStart(inside[0]).IsEmpty)
        {
            Flush(literal, tokens);
            tokens.Add(new FormatToken(FormatTokenKind.Elapsed, unit.ToString(), inside.Length));
            return null;
        }

        color = NamedColor(inside) ?? color;
        return null;
    }

    private static uint? NamedColor(string name)
    {
        if (name.StartsWith("Color", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(name.AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture, out int index))
        {
            return index switch
            {
                1 => 0xFF000000,
                2 => 0xFFFFFFFF,
                3 => 0xFFFF0000,
                4 => 0xFF00FF00,
                5 => 0xFF0000FF,
                6 => 0xFFFFFF00,
                7 => 0xFFFF00FF,
                8 => 0xFF00FFFF,
                _ => null,
            };
        }

        return name.ToUpperInvariant() switch
        {
            "BLACK" => 0xFF000000,
            "WHITE" => 0xFFFFFFFF,
            "RED" => 0xFFFF0000,
            "GREEN" => 0xFF00FF00,
            "BLUE" => 0xFF0000FF,
            "YELLOW" => 0xFFFFFF00,
            "MAGENTA" => 0xFFFF00FF,
            "CYAN" => 0xFF00FFFF,
            _ => null,
        };
    }

    /// <summary>An <c>m</c> or <c>mm</c> right after an hour, or right before a second, is minutes.</summary>
    private static void ResolveMinutes(List<FormatToken> tokens)
    {
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i] is not { Kind: FormatTokenKind.Month, Count: <= 2 })
            {
                continue;
            }

            FormatTokenKind? before = NeighbourTime(tokens, i, -1);
            FormatTokenKind? after = NeighbourTime(tokens, i, 1);
            if (before is FormatTokenKind.Hour || before is FormatTokenKind.Elapsed && tokens[PreviousTime(tokens, i)].Text == "h"
                || after is FormatTokenKind.Second || after is FormatTokenKind.Elapsed && tokens[NextTime(tokens, i)].Text == "s")
            {
                tokens[i] = tokens[i] with { Kind = FormatTokenKind.Minute };
            }
        }
    }

    /// <summary>A slash with no digit before it is just a character.</summary>
    private static void ResolveSlashes(List<FormatToken> tokens)
    {
        bool digits = false;
        for (int i = 0; i < tokens.Count; i++)
        {
            digits |= tokens[i].Kind == FormatTokenKind.Digit;
            if (tokens[i].Kind == FormatTokenKind.Slash && (!digits || tokens.Exists(token => token.IsDateOrTime)))
            {
                tokens[i] = new FormatToken(FormatTokenKind.Literal, "/");
            }
        }
    }

    private static FormatTokenKind? NeighbourTime(List<FormatToken> tokens, int i, int step)
    {
        int at = step < 0 ? PreviousTime(tokens, i) : NextTime(tokens, i);
        return at < 0 ? null : tokens[at].Kind;
    }

    private static int PreviousTime(List<FormatToken> tokens, int i)
    {
        for (int at = i - 1; at >= 0; at--)
        {
            if (tokens[at].IsDateOrTime)
            {
                return at;
            }
        }

        return -1;
    }

    private static int NextTime(List<FormatToken> tokens, int i)
    {
        for (int at = i + 1; at < tokens.Count; at++)
        {
            if (tokens[at].IsDateOrTime)
            {
                return at;
            }
        }

        return -1;
    }

    private static bool LastTimeIsSeconds(List<FormatToken> tokens)
    {
        int at = PreviousTime(tokens, tokens.Count);
        return at >= 0 && (tokens[at].Kind == FormatTokenKind.Second || tokens[at] is { Kind: FormatTokenKind.Elapsed, Text: "s" });
    }

    private static int Run(string text, int start, char c)
    {
        int length = 0;
        while (start + length < text.Length && text[start + length] == c)
        {
            length++;
        }

        return length;
    }

    private static void Flush(StringBuilder literal, List<FormatToken> tokens)
    {
        if (literal.Length > 0)
        {
            tokens.Add(new FormatToken(FormatTokenKind.Literal, literal.ToString()));
            literal.Clear();
        }
    }
}
