namespace Tekium.Commander.Core.Sheets;

/// <summary>One section of a number format code: what it writes, and the colour and condition it carries.</summary>
internal sealed class FormatSection
{
    public FormatSection(IReadOnlyList<FormatToken> tokens, uint? color, FormatCondition? condition)
    {
        Tokens = tokens;
        Color = color;
        Condition = condition;
        foreach (FormatToken token in tokens)
        {
            IsDate |= token.IsDateOrTime;
            IsGeneral |= token.Kind == FormatTokenKind.General;
            HasText |= token.Kind == FormatTokenKind.Text;
            HasDigits |= token.Kind == FormatTokenKind.Digit;
        }
    }

    public IReadOnlyList<FormatToken> Tokens { get; }

    public uint? Color { get; }

    public FormatCondition? Condition { get; }

    /// <summary>Whether it writes a date or a time.</summary>
    public bool IsDate { get; }

    public bool IsGeneral { get; }

    /// <summary>Whether it holds <c>@</c>.</summary>
    public bool HasText { get; }

    public bool HasDigits { get; }
}
