using Tekium.Commander.Core.Localization;
using Xunit;

namespace Tekium.Commander.Core.Tests.Localization;

public sealed class FormatTemplateTests
{
    [Theory]
    [InlineData("plain", 0)]
    [InlineData("{0} files", 1)]
    [InlineData("{1} of {0}", 2)]
    [InlineData("{0:N0} bytes", 1)]
    [InlineData("{0,8} x", 1)]
    [InlineData("{{literal}} {0}", 1)]
    public void CountsArguments(string template, int expected)
    {
        Assert.True(FormatTemplate.TryCountArguments(template, out int count));
        Assert.Equal(expected, count);
    }

    [Theory]
    [InlineData("{0")]
    [InlineData("{x}")]
    [InlineData("}")]
    [InlineData("{0}}")]
    public void RejectsInvalidTemplates(string template) => Assert.False(FormatTemplate.TryCountArguments(template, out _));

    [Theory]
    [InlineData("{0} files", "{0} archivos", true)]
    [InlineData("{0} files", "archivos", true)]
    [InlineData("{0} files", "{1} archivos", false)]
    [InlineData("{0} of {1}", "{1} de {0}", true)]
    [InlineData("{0} files", "{0 archivos", false)]
    public void TranslationIsCompatibleWithItsSource(string source, string translation, bool expected) =>
        Assert.Equal(expected, FormatTemplate.IsCompatible(source, translation));
}
