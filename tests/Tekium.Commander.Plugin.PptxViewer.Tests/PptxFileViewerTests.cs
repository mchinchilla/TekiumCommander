using System.IO.Compression;
using System.Text;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Plugin.Ooxml;
using Tekium.Commander.Testing;
using Xunit;
using static Tekium.Commander.Plugin.PptxViewer.Tests.Decks;

namespace Tekium.Commander.Plugin.PptxViewer.Tests;

/// <summary>Recognizing presentations, and what reading one gives when it cannot be read (docs/adr/0040).</summary>
public sealed class PptxFileViewerTests
{
    private static readonly byte[] Ole = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0, 0, 0];

    private readonly PptxFileViewer _viewer = new();

    [Fact]
    public void AZipWithAPresentationsPartsIsOneWhateverItsName() =>
        Assert.Equal(new Matched(OfficeFile.Signature), Match("data.bin", PptxBytes.Slide(string.Empty)));

    [Theory]
    [InlineData("deck.pptx")]
    [InlineData("deck.PPSX")]
    [InlineData("template.potm")]
    public void AZipNamedAsAPresentationIsOneLessSurely(string name) =>
        Assert.Equal(new Matched(OfficeFile.NamedAndConsistent), Match(name, Zip(("readme.txt", "hello"))));

    [Fact]
    public void AnyOtherZipIsNot()
    {
        Assert.Equal(new NoMatch(), Match("photos.zip", Zip(("readme.txt", "hello"))));
        Assert.Equal(new NoMatch(), Match("report.docx", Zip(("word/document.xml", "<document/>"))));
    }

    [Fact]
    public void ACompoundFileIsOneOnlyByItsName()
    {
        Assert.Equal(new Matched(OfficeFile.NamedAndConsistent), Match("locked.pptx", Ole));
        Assert.Equal(new NoMatch(), Match("old.ppt", Ole));
    }

    [Fact]
    public async Task AnEncryptedPresentationSaysSoAndALegacyOneIsUnsupported()
    {
        byte[] encrypted = [.. Ole, .. new byte[500], .. Encoding.Unicode.GetBytes("EncryptedPackage"), .. new byte[200]];

        Assert.Equal(UnreadableReason.Encrypted, Unreadable(await OpenResultAsync(encrypted, "locked.pptx")));
        Assert.Equal(UnreadableReason.Unsupported, Unreadable(await OpenResultAsync([.. Ole, .. new byte[700]], "old.pptx")));
    }

    [Fact]
    public void APackageWhoseMainPartIsNoPresentationIsUnsupported()
    {
        byte[] document = PptxBytes.Presentation(
            [new PptxSlide(string.Empty)],
            mainContentType: "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml");

        Assert.Equal(UnreadableReason.Unsupported, Unreadable(Parse(document)));
    }

    [Fact]
    public void APresentationWithNoSlidesIsUnsupported() =>
        Assert.Equal(UnreadableReason.Unsupported, Unreadable(Parse(PptxBytes.Presentation([]))));

    [Fact]
    public void ABrokenPackageOrPartIsDamaged()
    {
        byte[] deck = PptxBytes.Slide(string.Empty);
        byte[] cut = deck.AsSpan(0, deck.Length / 2).ToArray();
        byte[] badXml = PptxBytes.Slide("<p:sp>");

        Assert.Equal(UnreadableReason.Damaged, Unreadable(Parse(cut)));
        Assert.Equal(UnreadableReason.Damaged, Unreadable(Parse(badXml)));
    }

    [Fact]
    public void ThePluginMakesNoTypesOfItsOwnForTheAppToHold() =>
        // A one-element collection expression typed as a list is a compiler-made type in this assembly: one of them in
        // the presentation keeps the plugin's context alive after unloading (docs/adr/0040 §2).
        Assert.DoesNotContain(typeof(PptxFileViewer).Assembly.GetTypes(), type => type.Name.StartsWith("<>z__", StringComparison.Ordinal));

    [Fact]
    public void ReadingStopsWhenCancelled()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        byte[] deck = PptxBytes.Slide(string.Empty);

        Assert.IsType<Cancelled>(PptxFileViewer.Parse(Decks.Path, deck, deck.Length, cancelled.Token).Value);
    }

    [Fact]
    public void ADeckWithMoreThanTheViewerKeepsSaysItIsIncomplete()
    {
        string shapes = string.Concat(Enumerable.Range(4, 3).Select(id => PptxBytes.Shape(id, 0, 0, 127000, 127000, text: "Words")));
        byte[] deck = PptxBytes.Slide(shapes);

        Presentation whole = Read(deck);
        Presentation fewerShapes = Assert.IsType<SlideView>(PptxFileViewer.Parse(Decks.Path, deck, deck.Length, CancellationToken.None, new ContentBudget(2, 1000)).Value).Presentation;
        Presentation lessText = Assert.IsType<SlideView>(PptxFileViewer.Parse(Decks.Path, deck, deck.Length, CancellationToken.None, new ContentBudget(1000, 12)).Value).Presentation;

        Assert.False(whole.Incomplete);
        Assert.Equal((2, true), (fewerShapes.Slides[0].Elements.Count, fewerShapes.Incomplete));
        Assert.True(lessText.Incomplete);
        Assert.Equal(["Words", "Words"], lessText.Slides[0].Elements.Take(2).Select(element => Plain(Text(element))));
        Assert.Null(lessText.Slides[0].Elements[2].Content);   // its shape is drawn, its text is what was left out
    }

    [Fact]
    public void ThePresentationHasItsSlidesInOrderAndItsSize()
    {
        byte[] deck = PptxBytes.Presentation(
            [
                new PptxSlide(PptxBytes.Shape(4, 0, 0, 127000, 127000, text: "One")),
                new PptxSlide(PptxBytes.Shape(4, 0, 0, 127000, 127000, text: "Two")) { Attributes = "show=\"0\"", Notes = "Say it slowly" },
            ],
            size: "cx=\"12192000\" cy=\"6858000\"");

        Presentation presentation = Read(deck);

        Assert.Equal("PPTX", presentation.FormatName);
        Assert.Equal(deck.Length, presentation.Length);
        Assert.Equal((960, 540), (presentation.Width, presentation.Height));
        Assert.Equal(["One", "Two"], presentation.Slides.Select(slide => Plain(Text(slide.Elements[0]))));
        Assert.False(presentation.Slides[0].Hidden);
        Assert.True(presentation.Slides[1].Hidden);
        Assert.Empty(presentation.Slides[0].Notes);
        Assert.Equal("Say it slowly", string.Concat(presentation.Slides[1].Notes.SelectMany(paragraph => paragraph.Runs).Select(run => run.Text)));
    }

    [Fact]
    public void APresentationThatGivesNoSizeHasTheProgramsDefault()
    {
        Presentation presentation = Read(PptxBytes.Presentation([new PptxSlide(string.Empty)], size: string.Empty));

        Assert.Equal((720, 540), (presentation.Width, presentation.Height));
    }

    [Fact]
    public void StrictNamesAreReadAsTransitionalOnes()
    {
        byte[] deck = PptxBytes.Presentation([new PptxSlide(PptxBytes.Placeholder(2, "title", null, "Strictly"))], strict: true);

        SlideElement title = Single(deck);

        Assert.Equal("Strictly", Plain(Text(title)));
        Assert.Equal(44, Text(title).Paragraphs[0].Runs[0].Size);
    }

    [Fact]
    public void OfAnAlternateOnlyItsFallbackIsRead()
    {
        string alternate =
            "<mc:AlternateContent xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\">" +
            $"<mc:Choice Requires=\"p14\">{PptxBytes.Shape(4, 0, 0, 127000, 127000, text: "Choice")}</mc:Choice>" +
            $"<mc:Fallback>{PptxBytes.Shape(5, 0, 0, 127000, 127000, text: "Fallback")}</mc:Fallback>" +
            "</mc:AlternateContent>";

        Assert.Equal("Fallback", Plain(Text(Single(PptxBytes.Slide(alternate)))));
    }

    [Fact]
    public async Task APresentationIsReadThroughTheProviderWhole()
    {
        byte[] deck = PptxBytes.Slide(PptxBytes.Shape(4, 0, 0, 127000, 127000, text: "Through a stream"));
        var provider = new BytesProvider(randomAccess: false);
        VfsPath path = provider.Add("/inside.pptx", deck);

        OpenViewResult result = await _viewer.OpenAsync(new ViewerSource(provider, path, Probe("inside.pptx", deck)), CancellationToken.None);

        Presentation presentation = Assert.IsType<SlideView>(result.Value).Presentation;
        Assert.Equal("Through a stream", Plain(Text(presentation.Slides[0].Elements[0])));
    }

    private static OpenViewResult Parse(byte[] data) => PptxFileViewer.Parse(Decks.Path, data, data.Length, CancellationToken.None);

    private static UnreadableReason Unreadable(OpenViewResult result) => Assert.IsType<Unreadable>(result.Value).Reason;

    private static byte[] Zip(params (string Name, string Content)[] entries)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, string content) in entries)
            {
                using Stream stream = zip.CreateEntry(name).Open();
                stream.Write(Encoding.UTF8.GetBytes(content));
            }
        }

        return output.ToArray();
    }

    private static ViewerProbe Probe(string name, byte[] data) => new(name, data.Length, data.AsMemory(0, Math.Min(data.Length, ViewerProbe.HeadLength)));

    private ViewerMatch Match(string name, byte[] data) => _viewer.Match(Probe(name, data));

    private async Task<OpenViewResult> OpenResultAsync(byte[] data, string name)
    {
        var provider = new BytesProvider(randomAccess: true);
        VfsPath path = provider.Add("/" + name, data);
        return await _viewer.OpenAsync(new ViewerSource(provider, path, Probe(name, data)), CancellationToken.None);
    }
}
