using System.Globalization;
using System.Text;

namespace Tekium.Commander.Core.Sheets;

/// <summary>
/// Writes a number with a number section: digits, separators, percent, scaling, scientific notation and fractions, in
/// the user's separators. Rounds as spreadsheets do: to 15 significant digits first, then half away from zero, so 1.005
/// shows as 1.01 although the double is a little less.
/// </summary>
internal static class NumberWriter
{
    /// <summary>The General format's width: what fits in a column of the default width.</summary>
    private const int GeneralWidth = 11;

    public static string Write(FormatSection section, double value, CultureInfo culture)
    {
        IReadOnlyList<FormatToken> tokens = section.Tokens;
        if (section.IsGeneral)
        {
            var text = new StringBuilder();
            foreach (FormatToken token in tokens)
            {
                text.Append(token.Kind == FormatTokenKind.General ? General(value, culture) : Plain(token, culture));
            }

            return text.ToString();
        }

        if (!section.HasDigits)
        {
            var text = new StringBuilder();
            foreach (FormatToken token in tokens)
            {
                text.Append(Plain(token, culture));
            }

            return text.ToString();
        }

        int slash = IndexOf(tokens, FormatTokenKind.Slash);
        return slash >= 0 ? Fraction(tokens, slash, value, culture) : Decimal(tokens, value, culture);
    }

    /// <summary>The General format, for a value of any sign.</summary>
    public static string General(double value, CultureInfo culture)
    {
        if (value == 0 || double.IsNaN(value) || double.IsInfinity(value))
        {
            return "0";
        }

        string sign = value < 0 ? "-" : string.Empty;
        double magnitude = Math.Abs(value);
        int digits = (int)Math.Floor(Math.Log10(magnitude)) + 1;   // before the point; 0 or less for 0.0x
        string scientific = Scientific(magnitude, culture);
        if (digits > GeneralWidth)
        {
            return sign + scientific;
        }

        int decimals = digits >= 1 ? Math.Max(0, GeneralWidth - 1 - digits) : GeneralWidth - 2;
        string fixedText = Trim(Round(magnitude, decimals).ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture));

        // Fixed unless it shows fewer significant digits than scientific notation would.
        return sign + (Significant(fixedText) < Significant(scientific) ? scientific : Localize(fixedText, culture, grouping: false));
    }

    private static string Scientific(double magnitude, CultureInfo culture)
    {
        int exponent = (int)Math.Floor(Math.Log10(magnitude));
        decimal mantissa = Round(magnitude / Math.Pow(10, exponent), 5);
        if (mantissa >= 10)
        {
            mantissa /= 10;
            exponent++;
        }

        string text = Trim(mantissa.ToString("F5", CultureInfo.InvariantCulture));
        return Localize(text, culture, grouping: false) + (exponent < 0 ? "E-" : "E+")
            + Math.Abs(exponent).ToString("00", CultureInfo.InvariantCulture);
    }

    private static string Decimal(IReadOnlyList<FormatToken> tokens, double value, CultureInfo culture)
    {
        int exponentAt = IndexOf(tokens, FormatTokenKind.Exponent);
        int numberEnd = exponentAt < 0 ? tokens.Count : exponentAt;
        int point = IndexOf(tokens, FormatTokenKind.DecimalPoint, numberEnd);
        int integerEnd = point < 0 ? numberEnd : point;

        // Commas: between digits they group thousands; after the last digit each divides by a thousand.
        bool thousands = false;
        int scale = 0;
        int lastDigit = LastIndexOf(tokens, FormatTokenKind.Digit, numberEnd);
        int firstDigit = IndexOf(tokens, FormatTokenKind.Digit, numberEnd);
        int percents = 0;
        int decimals = 0;
        for (int i = 0; i < numberEnd; i++)
        {
            switch (tokens[i].Kind)
            {
                case FormatTokenKind.Comma when i > lastDigit:
                    scale++;
                    break;
                case FormatTokenKind.Comma when i > firstDigit && i < integerEnd:
                    thousands = true;
                    break;
                case FormatTokenKind.Percent:
                    percents++;
                    break;
                case FormatTokenKind.Digit when point >= 0 && i > point:
                    decimals++;
                    break;
            }
        }

        double magnitude = Math.Abs(value) * Math.Pow(100, percents) / Math.Pow(1000, scale);
        int exponent = 0;
        if (exponentAt >= 0)
        {
            int integerDigits = Count(tokens, FormatTokenKind.Digit, 0, integerEnd);
            exponent = ExponentFor(magnitude, Math.Max(integerDigits, 1), Engineering(tokens, integerEnd));
            magnitude /= Math.Pow(10, exponent);
            if (Round(magnitude, decimals) >= (decimal)Math.Pow(10, Math.Max(integerDigits, 1)))
            {
                magnitude /= 10;
                exponent++;
            }
        }

        decimal rounded = Round(magnitude, decimals);
        string all = rounded.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        int dot = all.IndexOf('.', StringComparison.Ordinal);
        string integer = dot < 0 ? all : all[..dot];
        string fraction = dot < 0 ? string.Empty : all[(dot + 1)..];
        if (integer == "0")
        {
            integer = string.Empty;   // a # before the point shows nothing for 0
        }

        var text = new StringBuilder();
        WriteInteger(text, tokens, integerEnd, integer, thousands, culture);
        if (point >= 0)
        {
            text.Append(culture.NumberFormat.NumberDecimalSeparator);
            WriteFraction(text, tokens, point + 1, numberEnd, fraction, culture);
        }

        if (exponentAt >= 0)
        {
            string sign = exponent < 0 ? "-" : tokens[exponentAt].Text == "+" ? "+" : string.Empty;
            int places = Count(tokens, FormatTokenKind.Digit, exponentAt + 1, tokens.Count);
            text.Append('E').Append(sign).Append(Math.Abs(exponent).ToString(new string('0', Math.Max(places, 1)), CultureInfo.InvariantCulture));
            for (int i = exponentAt + 1; i < tokens.Count; i++)
            {
                if (tokens[i].Kind != FormatTokenKind.Digit)
                {
                    text.Append(Plain(tokens[i], culture));
                }
            }
        }

        return text.ToString();
    }

    /// <summary>
    /// The integer part, written from the right: each placeholder takes a digit, the leftmost takes all that remain, and
    /// literals stay where they are (<c>000-00-0000</c>).
    /// </summary>
    private static void WriteInteger(StringBuilder text, IReadOnlyList<FormatToken> tokens, int end, string digits, bool thousands, CultureInfo culture)
    {
        int leftmost = IndexOf(tokens, FormatTokenKind.Digit, end);
        var reversed = new StringBuilder();
        int position = 0;
        string group = culture.NumberFormat.NumberGroupSeparator;
        for (int i = end - 1; i >= 0; i--)
        {
            FormatToken token = tokens[i];
            if (token.Kind == FormatTokenKind.Digit)
            {
                Place(reversed, PlaceholderDigit(token.Text[0], digits, position), position, thousands, group);
                position++;
                if (i == leftmost)
                {
                    for (; position < digits.Length; position++)
                    {
                        Place(reversed, digits[digits.Length - 1 - position].ToString(), position, thousands, group);
                    }
                }
            }
            else if (token.Kind != FormatTokenKind.Comma)
            {
                string plain = Plain(token, culture);
                for (int c = plain.Length - 1; c >= 0; c--)
                {
                    reversed.Append(plain[c]);
                }
            }
        }

        for (int c = reversed.Length - 1; c >= 0; c--)
        {
            text.Append(reversed[c]);
        }
    }

    private static void Place(StringBuilder reversed, string digit, int position, bool thousands, string group)
    {
        if (digit.Length == 0)
        {
            return;
        }

        if (thousands && position > 0 && position % 3 == 0 && digit != " ")
        {
            for (int c = group.Length - 1; c >= 0; c--)
            {
                reversed.Append(group[c]);
            }
        }

        reversed.Append(digit);
    }

    private static string PlaceholderDigit(char placeholder, string digits, int position) =>
        position < digits.Length ? digits[digits.Length - 1 - position].ToString()
        : placeholder switch
        {
            '0' => "0",
            '?' => " ",
            _ => string.Empty,
        };

    /// <summary>The decimals, from the left: trailing zeros show only for <c>0</c>, as spaces for <c>?</c>.</summary>
    private static void WriteFraction(StringBuilder text, IReadOnlyList<FormatToken> tokens, int start, int end, string digits, CultureInfo culture)
    {
        int significant = digits.TrimEnd('0').Length;
        int index = 0;
        for (int i = start; i < end; i++)
        {
            FormatToken token = tokens[i];
            if (token.Kind == FormatTokenKind.Digit)
            {
                text.Append(index < significant ? digits[index].ToString()
                    : token.Text[0] switch
                    {
                        '0' => "0",
                        '?' => " ",
                        _ => string.Empty,
                    });
                index++;
            }
            else if (token.Kind != FormatTokenKind.Comma)
            {
                text.Append(Plain(token, culture));
            }
        }
    }

    /// <summary><c># ?/?</c>, <c>?/8</c>, <c>?/?</c>: the closest fraction with as many denominator digits as there are placeholders.</summary>
    private static string Fraction(IReadOnlyList<FormatToken> tokens, int slash, double value, CultureInfo culture)
    {
        // The numerator is the run of digits right before the slash; digits before it, apart, are the whole part.
        int numeratorStart = slash;
        while (numeratorStart > 0 && tokens[numeratorStart - 1].Kind == FormatTokenKind.Digit)
        {
            numeratorStart--;
        }

        bool whole = IndexOf(tokens, FormatTokenKind.Digit, numeratorStart) >= 0;
        int denominatorEnd = slash + 1;
        var fixedDenominator = new StringBuilder();
        int denominatorPlaces = 0;
        while (denominatorEnd < tokens.Count && (tokens[denominatorEnd].Kind == FormatTokenKind.Digit
            || tokens[denominatorEnd] is { Kind: FormatTokenKind.Literal } literal && literal.Text.All(char.IsAsciiDigit)))
        {
            FormatToken token = tokens[denominatorEnd];
            fixedDenominator.Append(token.Kind == FormatTokenKind.Digit ? token.Text is "0" ? "0" : "?" : token.Text);
            denominatorPlaces += token.Kind == FormatTokenKind.Digit ? 1 : 0;
            denominatorEnd++;
        }

        double magnitude = Math.Abs(value);
        long integer = whole ? (long)Math.Floor(magnitude) : 0;
        double part = magnitude - integer;
        long numerator;
        long denominator;
        string written = fixedDenominator.ToString();
        if (written.Length > 0 && !written.Contains('?', StringComparison.Ordinal) && long.TryParse(written, NumberStyles.None, CultureInfo.InvariantCulture, out long given) && given > 0)
        {
            denominator = given;
            numerator = (long)Math.Round(part * given, MidpointRounding.AwayFromZero);
        }
        else
        {
            (numerator, denominator) = Closest(part, (long)Math.Pow(10, Math.Clamp(denominatorPlaces, 1, 4)) - 1);
        }

        if (whole && numerator == denominator)
        {
            integer++;
            numerator = 0;
        }

        var text = new StringBuilder();
        string integerDigits = integer == 0 ? string.Empty : integer.ToString(CultureInfo.InvariantCulture);
        if (whole)
        {
            WriteInteger(text, tokens, numeratorStart, integerDigits, thousands: false, culture);
        }

        if (numerator == 0 && whole && integer != 0)
        {
            // A whole number: the fraction's room is left blank.
            text.Append(' ', slash - numeratorStart + 1 + Math.Max(denominatorPlaces, written.Length));
        }
        else
        {
            text.Append(Placed(tokens, numeratorStart, slash, numerator.ToString(CultureInfo.InvariantCulture), padStart: true));
            text.Append('/');
            text.Append(written.Length > 0 && !written.Contains('?', StringComparison.Ordinal) && written.All(char.IsAsciiDigit) && denominatorPlaces == 0
                ? written
                : Placed(tokens, slash + 1, denominatorEnd, denominator.ToString(CultureInfo.InvariantCulture), padStart: false));
        }

        for (int i = denominatorEnd; i < tokens.Count; i++)
        {
            text.Append(Plain(tokens[i], culture));
        }

        return text.ToString();
    }

    /// <summary>Digits in a run of placeholders, padded on the side away from the slash.</summary>
    private static string Placed(IReadOnlyList<FormatToken> tokens, int start, int end, string digits, bool padStart)
    {
        int places = end - start;
        if (digits.Length >= places)
        {
            return digits;
        }

        var padding = new StringBuilder();
        for (int i = 0; i < places - digits.Length; i++)
        {
            char placeholder = tokens[padStart ? start + i : end - 1 - i].Text[0];
            padding.Append(placeholder switch
            {
                '0' => '0',
                '?' => ' ',
                _ => '\0',
            });
        }

        string pad = padding.ToString().Replace("\0", string.Empty, StringComparison.Ordinal);
        return padStart ? pad + digits : digits + pad;
    }

    /// <summary>The fraction closest to <paramref name="part"/> with a denominator up to <paramref name="maxDenominator"/>.</summary>
    private static (long Numerator, long Denominator) Closest(double part, long maxDenominator)
    {
        long bestNumerator = 0;
        long bestDenominator = 1;
        double bestError = part;
        for (long denominator = 1; denominator <= maxDenominator; denominator++)
        {
            long numerator = (long)Math.Round(part * denominator, MidpointRounding.AwayFromZero);
            double error = Math.Abs(part - (double)numerator / denominator);
            if (error < bestError - 1e-12)
            {
                bestError = error;
                bestNumerator = numerator;
                bestDenominator = denominator;
            }
        }

        return (bestNumerator, bestDenominator);
    }

    private static int ExponentFor(double magnitude, int integerDigits, bool engineering)
    {
        if (magnitude == 0)
        {
            return 0;
        }

        int exponent = (int)Math.Floor(Math.Log10(magnitude));
        return engineering
            ? (int)Math.Floor((double)exponent / integerDigits) * integerDigits
            : exponent - (integerDigits - 1);
    }

    /// <summary>Engineering notation: several integer placeholders, the first a <c>#</c> (<c>##0.0E+0</c>).</summary>
    private static bool Engineering(IReadOnlyList<FormatToken> tokens, int integerEnd)
    {
        int first = IndexOf(tokens, FormatTokenKind.Digit, integerEnd);
        return first >= 0 && tokens[first].Text == "#" && Count(tokens, FormatTokenKind.Digit, 0, integerEnd) > 1;
    }

    /// <summary>Rounded as a spreadsheet does: 15 significant digits, then half away from zero.</summary>
    private static decimal Round(double magnitude, int decimals)
    {
        if (magnitude >= 7.9e27)
        {
            return decimal.MaxValue;
        }

        // 15 significant digits, as the value was typed: 1.0049999999999999 is 1.005 again.
        decimal exact = decimal.Parse(magnitude.ToString("G15", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);
        return Math.Round(exact, Math.Min(decimals, 28), MidpointRounding.AwayFromZero);
    }

    private static string Plain(FormatToken token, CultureInfo culture) => token.Kind switch
    {
        FormatTokenKind.Literal => token.Text,
        FormatTokenKind.DecimalPoint => culture.NumberFormat.NumberDecimalSeparator,
        FormatTokenKind.Percent => "%",
        FormatTokenKind.Slash => "/",
        _ => string.Empty,
    };

    private static string Localize(string invariant, CultureInfo culture, bool grouping) =>
        grouping ? invariant : invariant.Replace(".", culture.NumberFormat.NumberDecimalSeparator, StringComparison.Ordinal);

    private static string Trim(string text) => text.Contains('.', StringComparison.Ordinal) ? text.TrimEnd('0').TrimEnd('.') : text;

    private static int Significant(string text)
    {
        int count = 0;
        bool started = false;
        foreach (char c in text)
        {
            if (c is 'E')
            {
                break;
            }

            if (char.IsAsciiDigit(c))
            {
                started |= c != '0';
                count += started ? 1 : 0;
            }
        }

        return count;
    }

    private static int IndexOf(IReadOnlyList<FormatToken> tokens, FormatTokenKind kind, int end = int.MaxValue)
    {
        for (int i = 0; i < Math.Min(end, tokens.Count); i++)
        {
            if (tokens[i].Kind == kind)
            {
                return i;
            }
        }

        return -1;
    }

    private static int LastIndexOf(IReadOnlyList<FormatToken> tokens, FormatTokenKind kind, int end)
    {
        for (int i = Math.Min(end, tokens.Count) - 1; i >= 0; i--)
        {
            if (tokens[i].Kind == kind)
            {
                return i;
            }
        }

        return -1;
    }

    private static int Count(IReadOnlyList<FormatToken> tokens, FormatTokenKind kind, int start, int end)
    {
        int count = 0;
        for (int i = start; i < Math.Min(end, tokens.Count); i++)
        {
            count += tokens[i].Kind == kind ? 1 : 0;
        }

        return count;
    }
}
