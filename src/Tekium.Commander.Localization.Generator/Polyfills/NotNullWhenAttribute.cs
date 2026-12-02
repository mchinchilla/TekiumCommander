namespace System.Diagnostics.CodeAnalysis;

/// <summary>netstandard2.0 lacks the nullability attributes; the compiler only needs the type to exist.</summary>
[AttributeUsage(AttributeTargets.Parameter)]
internal sealed class NotNullWhenAttribute(bool returnValue) : Attribute
{
    public bool ReturnValue { get; } = returnValue;
}
