using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Core.Search;
using Xunit;

namespace Tekium.Commander.Core.Tests.Search;

/// <summary>A match on a page as rectangles to mark (docs/adr/0061): one per line it covers, never one per character.</summary>
public sealed class TextLineBoxesTests
{
    private static PageTextBox Box(float left, float top, float right, float bottom) => new(left, top, right, bottom);

    [Fact]
    public void CharactersOnOneLineBecomeOneBox()
    {
        PageTextBox[] boxes = [Box(10, 100, 16, 112), Box(16, 101, 22, 112), Box(22, 99, 27, 112)];

        Assert.Equal([Box(10, 99, 27, 112)], TextLineBoxes.Merge(boxes));
    }

    [Fact]
    public void AMatchThatGoesOnToTheNextLineIsTwoBoxes()
    {
        // "end" at the end of a line, an added line break with no box, "go" at the start of the next.
        PageTextBox[] boxes =
        [
            Box(400, 100, 406, 112), Box(406, 100, 412, 112), Box(412, 100, 418, 112),
            default,
            Box(50, 116, 56, 128), Box(56, 116, 62, 128),
        ];

        Assert.Equal([Box(400, 100, 418, 112), Box(50, 116, 62, 128)], TextLineBoxes.Merge(boxes));
    }

    [Fact]
    public void AColumnBesideIsAnotherBoxEvenAtTheSameHeight()
    {
        PageTextBox[] boxes = [Box(10, 100, 16, 112), Box(300, 100, 306, 112)];

        Assert.Equal(2, TextLineBoxes.Merge(boxes).Length);
    }

    [Fact]
    public void NothingDrawnIsNoBox()
    {
        Assert.Empty(TextLineBoxes.Merge([default, default]));
        Assert.Empty(TextLineBoxes.Merge([]));
    }
}
