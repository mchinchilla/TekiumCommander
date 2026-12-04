namespace Tekium.Commander.Core.Sheets;

/// <summary>What one piece of a number format code stands for.</summary>
internal enum FormatTokenKind
{
    /// <summary>Text written as it is.</summary>
    Literal,
    /// <summary><c>0</c>, <c>#</c> or <c>?</c>: a digit, padded with a zero, nothing or a space.</summary>
    Digit,
    /// <summary><c>.</c> in a number: the user's decimal separator.</summary>
    DecimalPoint,
    /// <summary><c>,</c>: thousands between digits, a division by a thousand after them.</summary>
    Comma,
    /// <summary><c>%</c>: the value times a hundred.</summary>
    Percent,
    /// <summary><c>E+</c> or <c>E-</c>: scientific notation; the text holds the sign character.</summary>
    Exponent,
    /// <summary><c>/</c> between digits: a fraction.</summary>
    Slash,
    /// <summary><c>@</c>: the cell's text.</summary>
    Text,
    /// <summary><c>General</c>: the value as the General format shows it.</summary>
    General,
    /// <summary>A run of <c>y</c>; the count is its length.</summary>
    Year,
    /// <summary>A run of <c>m</c> that means the month.</summary>
    Month,
    /// <summary>A run of <c>d</c>.</summary>
    Day,
    /// <summary>A run of <c>h</c>.</summary>
    Hour,
    /// <summary>A run of <c>m</c> after an hour or before a second.</summary>
    Minute,
    /// <summary>A run of <c>s</c>.</summary>
    Second,
    /// <summary><c>.0</c> after seconds: tenths, hundredths or thousandths; the count is the digits.</summary>
    SecondFraction,
    /// <summary><c>[h]</c>, <c>[m]</c> or <c>[s]</c>: time elapsed, past 24 hours; the text holds the unit letter.</summary>
    Elapsed,
    /// <summary><c>AM/PM</c>: the user's designator, and a 12-hour clock.</summary>
    AmPm,
    /// <summary><c>A/P</c>: A or P as written, and a 12-hour clock.</summary>
    AP,
}
