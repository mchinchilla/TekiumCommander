using Tekium.Commander.App.Viewing;
using Xunit;

namespace Tekium.Commander.App.Tests.Viewing;

public sealed class TextViewerViewModelTests
{
    [Theory]
    [InlineData("no tabs", "no tabs")]
    [InlineData("\tx", "    x")]
    [InlineData("ab\tc", "ab  c")]
    [InlineData("abcd\te", "abcd    e")]
    [InlineData("a\t\tb", "a       b")]
    public void TabsExpandToTheNextStop(string line, string shown) =>
        Assert.Equal(shown, TextViewerViewModel.ExpandTabs(line));
}
