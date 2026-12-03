using Tekium.Commander.Core.Listing;
using Xunit;

namespace Tekium.Commander.Core.Tests.Listing;

/// <summary>What the typed-ahead text is, keystroke by keystroke (docs/adr/0026). Time is passed in: no clock.</summary>
public sealed class TypeAheadTests
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1);

    [Fact]
    public void TypingAppendsWhileTheKeysComeQuickly()
    {
        var typing = new TypeAhead(Pause);

        Assert.True(typing.Type("r", At(0)));
        Assert.True(typing.Type("e", At(400)));
        Assert.True(typing.Type("a", At(800)));

        Assert.Equal(new TypeAheadQuery("rea", Cycle: false), typing.Query);
    }

    [Fact]
    public void APauseStartsOver()
    {
        var typing = new TypeAhead(Pause);
        typing.Type("r", At(0));

        typing.Type("d", At(1000));

        Assert.Equal("d", typing.Query.Prefix);
    }

    [Fact]
    public void ThePauseCountsFromTheLastKeyNotTheFirst()
    {
        var typing = new TypeAhead(Pause);
        typing.Type("a", At(0));
        typing.Type("b", At(900));

        typing.Type("c", At(1800));

        Assert.Equal("abc", typing.Query.Prefix);
    }

    [Fact]
    public void TheSameLetterAgainCyclesThroughWhatStartsWithIt()
    {
        var typing = new TypeAhead(Pause);
        typing.Type("b", At(0));
        Assert.False(typing.Query.Cycle);

        typing.Type("b", At(100));
        typing.Type("b", At(200));

        Assert.Equal(new TypeAheadQuery("b", Cycle: true), typing.Query);
    }

    [Fact]
    public void ADifferentLetterAfterARepeatIsAPrefixAgain()
    {
        var typing = new TypeAhead(Pause);
        typing.Type("b", At(0));
        typing.Type("b", At(100));

        typing.Type("c", At(200));

        Assert.Equal(new TypeAheadQuery("bbc", Cycle: false), typing.Query);
    }

    [Fact]
    public void IsActiveOnlyWithTextAndBeforeThePause()
    {
        var typing = new TypeAhead(Pause);
        Assert.False(typing.IsActive(At(0)));

        typing.Type("a", At(0));

        Assert.True(typing.IsActive(At(999)));
        Assert.False(typing.IsActive(At(1000)));
    }

    [Fact]
    public void BackspaceRemovesTheLastCharacterWhileActive()
    {
        var typing = new TypeAhead(Pause);
        typing.Type("ab", At(0));

        Assert.True(typing.Backspace(At(100)));

        Assert.Equal("a", typing.Query.Prefix);
    }

    [Fact]
    public void BackspaceKeepsTheSearchAliveForAnotherPause()
    {
        var typing = new TypeAhead(Pause);
        typing.Type("ab", At(0));
        typing.Backspace(At(900));

        Assert.True(typing.IsActive(At(1500)));
    }

    [Fact]
    public void BackspaceRemovesAWholeCharacterNotHalfOfIt()
    {
        var typing = new TypeAhead(Pause);
        typing.Type("aé", At(0));   // "e" and a combining acute: one character on screen
        typing.Type("\U0001F600", At(10)); // outside the BMP: two chars in UTF-16

        typing.Backspace(At(20));
        Assert.Equal("aé", typing.Query.Prefix);

        typing.Backspace(At(30));
        Assert.Equal("a", typing.Query.Prefix);
    }

    [Fact]
    public void BackspaceAfterThePauseIsNotForTheSearch()
    {
        var typing = new TypeAhead(Pause);
        typing.Type("ab", At(0));

        Assert.False(typing.Backspace(At(1000)));
        Assert.False(typing.IsActive(At(1000)));
    }

    [Fact]
    public void BackspaceOfTheLastCharacterEndsTheSearch()
    {
        var typing = new TypeAhead(Pause);
        typing.Type("a", At(0));

        Assert.True(typing.Backspace(At(100)));

        Assert.False(typing.IsActive(At(100)));
    }

    [Theory]
    [InlineData("\u0001")]   // Ctrl+A arrives as text on some platforms
    [InlineData("\u001b")]   // Esc
    [InlineData("\t")]
    [InlineData("\r")]
    [InlineData("\u007f")]   // Delete
    [InlineData("")]
    public void ControlCharactersAreNotSearchText(string typed)
    {
        var typing = new TypeAhead(Pause);
        typing.Type("a", At(0));

        Assert.False(typing.Type(typed, At(100)));

        Assert.Equal("a", typing.Query.Prefix);
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("\u00A0")]   // no-break space
    [InlineData("\u3000")]   // ideographic space
    public void ASearchDoesNotStartWithSpace(string typed)
    {
        // Space marks a row when no search is under way; if the platform still delivers its text, it must not start one.
        var typing = new TypeAhead(Pause);

        Assert.False(typing.Type(typed, At(0)));

        Assert.False(typing.IsActive(At(0)));
    }

    [Fact]
    public void ASpaceAfterThePauseDoesNotStartANewSearch()
    {
        var typing = new TypeAhead(Pause);
        typing.Type("a", At(0));

        Assert.False(typing.Type(" ", At(1000)));

        Assert.False(typing.IsActive(At(1000)));
    }

    [Fact]
    public void ASpaceWithinASearchIsPartOfIt()
    {
        var typing = new TypeAhead(Pause);
        typing.Type("my", At(0));

        Assert.True(typing.Type(" ", At(100)));

        Assert.Equal("my ", typing.Query.Prefix);
    }

    [Fact]
    public void ClearEndsTheSearch()
    {
        var typing = new TypeAhead(Pause);
        typing.Type("a", At(0));

        typing.Clear();

        Assert.False(typing.IsActive(At(10)));
        Assert.Equal(string.Empty, typing.Query.Prefix);
    }

    private static TimeSpan At(int milliseconds) => TimeSpan.FromMilliseconds(milliseconds);
}
