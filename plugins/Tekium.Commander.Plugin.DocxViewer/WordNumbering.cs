using System.Globalization;
using System.Text;
using System.Xml;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.DocxViewer;

/// <summary>
/// The document's lists (<c>numbering.xml</c>), and the counting through them: each numbered paragraph gets its marker
/// already written ("2.", "b)", "1.3.", "•") in document order.
/// </summary>
internal sealed class WordNumbering
{
    private const int Levels = 9;

    /// <summary>A level not counted yet since the list began, or since a level above it moved on.</summary>
    private const int NotStarted = int.MinValue;

    private readonly Dictionary<int, NumberingLevel[]> _abstracts = [];
    private readonly Dictionary<int, (int AbstractId, Dictionary<int, int>? StartOverrides)> _numbers = [];
    private readonly Dictionary<int, int[]> _counters = [];

    /// <summary>No lists: a document without <c>numbering.xml</c>.</summary>
    internal static WordNumbering None => new();

    /// <summary>Reads <c>numbering.xml</c> to its end.</summary>
    public static WordNumbering Read(XmlReader reader)
    {
        var numbering = new WordNumbering();
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || !WordReading.IsWord(reader))
            {
                continue;
            }

            if (reader.LocalName == "abstractNum" && OoxmlReading.Integer(reader, "abstractNumId") is int abstractId)
            {
                numbering._abstracts[abstractId] = ReadLevels(reader);
            }
            else if (reader.LocalName == "num" && OoxmlReading.Integer(reader, "numId") is int numberingId)
            {
                numbering.ReadNumber(reader, numberingId);
            }
        }

        return numbering;
    }

    /// <summary>
    /// Counts the next paragraph of list <paramref name="numberingId"/> at <paramref name="level"/> and returns its
    /// marker: null when there is no such list, empty when the level shows none.
    /// </summary>
    public string? Next(int numberingId, int level)
    {
        if (!_numbers.TryGetValue(numberingId, out var number) || !_abstracts.TryGetValue(number.AbstractId, out NumberingLevel[]? levels))
        {
            return null;
        }

        level = Math.Clamp(level, 0, Levels - 1);

        // Lists that share a definition count on together, as in Word; one that restarts its numbers counts alone.
        int key = number.StartOverrides is null ? number.AbstractId : -1 - numberingId;
        if (!_counters.TryGetValue(key, out int[]? counters))
        {
            counters = new int[Levels];
            Array.Fill(counters, NotStarted);
            _counters[key] = counters;
        }

        counters[level] = counters[level] == NotStarted ? StartOf(number.StartOverrides, levels, level) : counters[level] + 1;
        for (int deeper = level + 1; deeper < Levels; deeper++)
        {
            counters[deeper] = NotStarted;
        }

        NumberingLevel current = levels[level];
        if (current.Format == "none")
        {
            return string.Empty;
        }

        if (current.Format == "bullet")
        {
            return Bullet(current.Text);
        }

        var marker = new StringBuilder(current.Text.Length + 4);
        string text = current.Text;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '%' && i + 1 < text.Length && text[i + 1] is >= '1' and <= '9')
            {
                int at = text[i + 1] - '1';
                int value = counters[at] == NotStarted ? StartOf(number.StartOverrides, levels, at) : counters[at];
                AppendNumber(marker, levels[at].Format, value);
                i++;
            }
            else
            {
                marker.Append(text[i]);
            }
        }

        return marker.ToString();
    }

    private static int StartOf(Dictionary<int, int>? overrides, NumberingLevel[] levels, int level) =>
        overrides is not null && overrides.TryGetValue(level, out int start) ? start : levels[level].Start;

    /// <summary>
    /// A bullet as text. Word draws most bullets from Symbol or Wingdings, whose characters sit in the private use area
    /// and mean nothing in another face: the usual ones are mapped, the rest become a plain bullet.
    /// </summary>
    private static string Bullet(string text)
    {
        if (text.Length != 1 || text[0] is < '' or > '')
        {
            return text.Length == 0 ? "•" : text;
        }

        return text[0] switch
        {
            '' => "▪",
            '' => "➢",
            '' => "✓",
            '' => "❖",
            '' => "◦",
            _ => "•",
        };
    }

    private static void AppendNumber(StringBuilder marker, string format, int value)
    {
        switch (format)
        {
            case "lowerLetter":
                AppendLetters(marker, value, 'a');
                break;
            case "upperLetter":
                AppendLetters(marker, value, 'A');
                break;
            case "lowerRoman":
                marker.Append(Roman(value, lower: true));
                break;
            case "upperRoman":
                marker.Append(Roman(value, lower: false));
                break;
            case "decimalZero":
                marker.Append(value.ToString("00", CultureInfo.InvariantCulture));
                break;
            default:
                // decimal, and every format this viewer does not write (ordinal, cardinal text, other scripts): a number
                // is never wrong, only plainer.
                marker.Append(value.ToString(CultureInfo.InvariantCulture));
                break;
        }
    }

    /// <summary>a…z, then aa…zz, as Word counts.</summary>
    private static void AppendLetters(StringBuilder marker, int value, char first)
    {
        if (value <= 0)
        {
            marker.Append(value.ToString(CultureInfo.InvariantCulture));
            return;
        }

        int repeat = ((value - 1) / 26) + 1;
        marker.Append((char)(first + ((value - 1) % 26)), repeat);
    }

    private static string Roman(int value, bool lower)
    {
        if (value is <= 0 or >= 4000)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        ReadOnlySpan<int> values = [1000, 900, 500, 400, 100, 90, 50, 40, 10, 9, 5, 4, 1];
        string[] symbols = lower
            ? ["m", "cm", "d", "cd", "c", "xc", "l", "xl", "x", "ix", "v", "iv", "i"]
            : ["M", "CM", "D", "CD", "C", "XC", "L", "XL", "X", "IX", "V", "IV", "I"];
        var roman = new StringBuilder();
        for (int i = 0; i < values.Length; i++)
        {
            while (value >= values[i])
            {
                roman.Append(symbols[i]);
                value -= values[i];
            }
        }

        return roman.ToString();
    }

    private static NumberingLevel[] ReadLevels(XmlReader reader)
    {
        var levels = new NumberingLevel[Levels];
        for (int i = 0; i < Levels; i++)
        {
            levels[i] = new NumberingLevel("decimal", "%" + (i + 1).ToString(CultureInfo.InvariantCulture) + ".", 1);
        }

        if (reader.IsEmptyElement)
        {
            return levels;
        }

        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (WordReading.IsWord(reader, "lvl") && OoxmlReading.Integer(reader, "ilvl") is >= 0 and < Levels and int level)
            {
                levels[level] = ReadLevel(reader, levels[level]);
            }
            else
            {
                OoxmlReading.Skip(reader);
            }
        }

        return levels;
    }

    private static NumberingLevel ReadLevel(XmlReader reader, NumberingLevel level)
    {
        if (reader.IsEmptyElement)
        {
            return level;
        }

        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (WordReading.IsWord(reader))
            {
                level = reader.LocalName switch
                {
                    "numFmt" => level with { Format = OoxmlReading.Attribute(reader, "val") ?? level.Format },
                    "lvlText" => level with { Text = OoxmlReading.Attribute(reader, "val") ?? string.Empty },
                    "start" => level with { Start = OoxmlReading.Integer(reader, "val") ?? level.Start },
                    _ => level,
                };
            }

            OoxmlReading.Skip(reader);
        }

        return level;
    }

    private void ReadNumber(XmlReader reader, int numberingId)
    {
        int abstractId = -1;
        Dictionary<int, int>? overrides = null;
        if (!reader.IsEmptyElement)
        {
            int depth = reader.Depth;
            while (OoxmlReading.NextChild(reader, depth))
            {
                if (WordReading.IsWord(reader, "abstractNumId"))
                {
                    abstractId = OoxmlReading.Integer(reader, "val") ?? -1;
                    OoxmlReading.Skip(reader);
                }
                else if (WordReading.IsWord(reader, "lvlOverride") && OoxmlReading.Integer(reader, "ilvl") is >= 0 and < Levels and int level)
                {
                    if (ReadStartOverride(reader) is int start)
                    {
                        overrides ??= [];
                        overrides[level] = start;
                    }
                }
                else
                {
                    OoxmlReading.Skip(reader);
                }
            }
        }

        _numbers[numberingId] = (abstractId, overrides);
    }

    private static int? ReadStartOverride(XmlReader reader)
    {
        int? start = null;
        if (reader.IsEmptyElement)
        {
            return start;
        }

        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (WordReading.IsWord(reader, "startOverride"))
            {
                start = OoxmlReading.Integer(reader, "val");
            }

            OoxmlReading.Skip(reader);
        }

        return start;
    }
}
