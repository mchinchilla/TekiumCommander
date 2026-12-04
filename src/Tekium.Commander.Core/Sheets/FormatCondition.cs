namespace Tekium.Commander.Core.Sheets;

/// <summary>A section's condition, <c>[&gt;=100]</c>: the section applies to the values it holds for.</summary>
internal readonly record struct FormatCondition(string Operator, double Operand)
{
    public bool Holds(double value) => Operator switch
    {
        "<" => value < Operand,
        "<=" => value <= Operand,
        ">" => value > Operand,
        ">=" => value >= Operand,
        "<>" => value != Operand,
        _ => value == Operand,   // "=": the only other operator the parser keeps
    };
}
