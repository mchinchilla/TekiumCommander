using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.Abstractions.Modules;

/// <summary>Outcome of a registration. A clash between plugins is expected, not a bug.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
public union RegistrationResult(Registered, SchemeTaken, SuffixTaken);
