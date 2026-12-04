using System.Globalization;
using System.Text;

namespace Tekium.Commander.Core.Sheets;

/// <summary>
/// A number format code, parsed once and used for every cell that has it (docs/adr/0039 §4). Separators, month and
/// day names come from the culture it formats in, as a spreadsheet shows a workbook on the user's system. A code is
/// data from a file: whatever it holds, formatting writes something and never throws.
/// </summary>
internal sealed class CellFormat
{
    private readonly string _code;
    private readonly bool _system;
    private List<FormatSection> _sections;
    private CultureInfo _culture;

    private CellFormat(string code)
    {
        _code = code;
        _culture = CultureInfo.InvariantCulture;
        _sections = FormatCodeParser.Parse(code, _culture);
        _system = code.Contains("-F800]", StringComparison.OrdinalIgnoreCase) || code.Contains("-F400]", StringComparison.OrdinalIgnoreCase);
        if (_sections.Count == 0 || _sections.Count == 1 && _sections[0].Tokens.Count == 0 && code.Length == 0)
        {
            _sections = FormatCodeParser.Parse("General", _culture);
        }

        IsDate = _sections[0].IsDate;
    }

    /// <summary>The General format, the default.</summary>
    public static CellFormat General { get; } = new("General");

    /// <summary>Whether a number in it is shown as a date or a time.</summary>
    public bool IsDate { get; }

    public static CellFormat Parse(string code) =>
        string.IsNullOrEmpty(code) || code.Equals("General", StringComparison.OrdinalIgnoreCase) ? General : new CellFormat(code);

    public FormattedCell Format(double value, bool date1904, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        List<FormatSection> sections = Sections(culture);
        (FormatSection section, bool signed) = Choose(sections, value);
        double shown = signed ? value : Math.Abs(value);
        string text = section.Tokens.Count == 0 ? string.Empty
            : section.IsDate ? DateWriter.Write(section, value, date1904, culture)
            : section.HasDigits || section.IsGeneral ? Signed(NumberWriter.Write(section, shown, culture), shown, section)
            : NumberWriter.Write(section, shown, culture);
        return new FormattedCell(text, section.Color);
    }

    /// <summary>Text in a cell with this format: through its text section, or as it is when it has none.</summary>
    public string FormatText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        FormatSection? section = _sections.Count >= 4 ? _sections[3]
            : _sections.Count == 1 && _sections[0].HasText ? _sections[0]
            : null;
        if (section is null)
        {
            return text;
        }

        var written = new StringBuilder();
        foreach (FormatToken token in section.Tokens)
        {
            written.Append(token.Kind switch
            {
                FormatTokenKind.Text => text,
                FormatTokenKind.Literal => token.Text,
                _ => string.Empty,
            });
        }

        return written.ToString();
    }

    /// <summary>The section for a value, and whether the value keeps its sign (only a section that does not stand for negatives).</summary>
    private static (FormatSection Section, bool Signed) Choose(List<FormatSection> sections, double value)
    {
        int numeric = Math.Min(sections.Count, 3);
        bool conditional = false;
        for (int i = 0; i < numeric; i++)
        {
            conditional |= sections[i].Condition is not null;
        }

        if (conditional)
        {
            for (int i = 0; i < numeric; i++)
            {
                if (sections[i].Condition is { } condition)
                {
                    if (condition.Holds(value))
                    {
                        return (sections[i], true);
                    }
                }
                else
                {
                    return (sections[i], true);   // the first without a condition takes the rest
                }
            }

            return (sections[numeric - 1], true);
        }

        return numeric switch
        {
            1 => (sections[0], true),
            2 => value < 0 ? (sections[1], false) : (sections[0], true),
            _ => value < 0 ? (sections[1], false) : value == 0 ? (sections[2], true) : (sections[0], true),
        };
    }

    /// <summary>A minus in front of a negative number that its section wrote without one.</summary>
    private static string Signed(string text, double value, FormatSection section) =>
        value < 0 && !section.IsGeneral ? "-" + text : text;

    private List<FormatSection> Sections(CultureInfo culture)
    {
        if (!_system || ReferenceEquals(culture, _culture))
        {
            return _sections;
        }

        // The system's long date or time is the culture's pattern: parsed again for each culture it is shown in.
        _sections = FormatCodeParser.Parse(_code, culture);
        _culture = culture;
        return _sections;
    }
}
