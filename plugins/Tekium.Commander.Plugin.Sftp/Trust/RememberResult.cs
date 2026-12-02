using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.Plugin.Sftp.Trust;

/// <summary>Whether an accepted key was saved. Switch on it exhaustively, never with <c>_</c>.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union RememberResult(KeySaved, KeyNotSaved);
