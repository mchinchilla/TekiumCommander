namespace Tekium.Commander.Core.Sheets;

/// <summary>One piece of a number format section.</summary>
/// <param name="Kind">What it stands for.</param>
/// <param name="Text">A literal's text, a digit's placeholder, an exponent's sign, an elapsed unit, AM/PM's case.</param>
/// <param name="Count">A date or time run's length; fractional second digits.</param>
internal readonly record struct FormatToken(FormatTokenKind Kind, string Text, int Count = 0)
{
    public bool IsDateOrTime => Kind is FormatTokenKind.Year or FormatTokenKind.Month or FormatTokenKind.Day or FormatTokenKind.Hour
        or FormatTokenKind.Minute or FormatTokenKind.Second or FormatTokenKind.SecondFraction or FormatTokenKind.Elapsed
        or FormatTokenKind.AmPm or FormatTokenKind.AP;
}
