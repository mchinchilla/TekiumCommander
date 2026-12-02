using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Abstractions.Prompts;

/// <summary>The user's answer to a <see cref="SecretQuestion"/>. Switch on it exhaustively, never with <c>_</c>.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
public union SecretAnswer(SecretGiven, Declined, Cancelled);
