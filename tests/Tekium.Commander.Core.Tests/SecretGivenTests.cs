using Tekium.Commander.Abstractions.Prompts;
using Xunit;

namespace Tekium.Commander.Core.Tests;

/// <summary>A typed secret never shows up in text: a log line, an assertion message, a debugger's display.</summary>
public sealed class SecretGivenTests
{
    [Fact]
    public void ItsTextNeverHoldsTheSecret()
    {
        var given = new SecretGiven("hunter2");
        SecretAnswer answer = given;

        Assert.DoesNotContain("hunter2", given.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", $"{given}", StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", answer.ToString() ?? string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", answer.Value?.ToString() ?? string.Empty, StringComparison.Ordinal);
    }
}
