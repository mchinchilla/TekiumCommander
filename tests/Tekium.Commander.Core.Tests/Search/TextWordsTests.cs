using Tekium.Commander.Core.Search;
using Xunit;

namespace Tekium.Commander.Core.Tests.Search;

/// <summary>What a double click takes (docs/adr/0068).</summary>
public sealed class TextWordsTests
{
    [Theory]
    [InlineData("one two_2 three", 5, "two_2")]
    [InlineData("one two", 0, "one")]
    [InlineData("one two", 6, "two")]
    [InlineData("one two", 7, "two")]       // past the end: the last word
    [InlineData("a   b", 2, "   ")]
    [InlineData("if (x != y)", 6, "!=")]
    [InlineData("canción nueva", 5, "canción")]
    [InlineData("cancio\u0301n", 2, "cancio\u0301n")]   // a combining accent is part of its word
    [InlineData("", 0, "")]
    public void TheRunOfTheSameKind(string line, int index, string expected)
    {
        ArgumentNullException.ThrowIfNull(line);
        TextMatch word = TextWords.At(line, index);

        Assert.Equal(expected, line.Substring(word.Start, word.Length));
    }
}
