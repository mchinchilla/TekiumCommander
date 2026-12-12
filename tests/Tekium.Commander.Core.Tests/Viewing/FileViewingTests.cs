using System.Text;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Core.Viewing;
using Xunit;

namespace Tekium.Commander.Core.Tests.Viewing;

/// <summary>F3: which viewer opens a file, and what it is shown first (docs/adr/0035 §3).</summary>
public sealed class FileViewingTests
{
    private readonly ByteFiles _files = new();
    private readonly ModuleCatalog _catalog = new();

    public FileViewingTests() => _catalog.Load(new FakeModule("files", _files));

    [Fact]
    public async Task TheMostConfidentViewerOpensTheFile()
    {
        VfsPath path = _files.Add("/notes.txt", Encoding.UTF8.GetBytes("hello"));
        var weak = new FakeViewer(new Matched(20));
        var strong = new FakeViewer(new Matched(60));
        _catalog.Load(new ViewerModule("weak", weak));
        _catalog.Load(new ViewerModule("strong", strong));

        ViewResult result = await new FileViewing(_catalog).OpenAsync(path, CancellationToken.None);

        ViewOpened opened = Assert.IsType<ViewOpened>(result.Value);
        Assert.Equal(["strong", "files"], opened.ModuleIds);
        Assert.Empty(weak.Opened);
        Assert.Equal(path, Assert.Single(strong.Opened).Path);
    }

    [Fact]
    public async Task AsTextTheMostConfidentViewerThatGivesTextOpensTheFile()
    {
        // A Markdown file: the Markdown viewer is surer, but the diff viewer needs its lines (docs/adr/0064).
        VfsPath path = _files.Add("/notes.md", Encoding.UTF8.GetBytes("# hello"));
        await using var image = new FakeViewer.EmptyImage();
        var rich = new FakeViewer(new Matched(80), () => new RichTextView(new RichDocument("Markdown", 7, [])));
        var picture = new FakeViewer(new Matched(70), () => new ImageView(image));
        var text = new FakeViewer(new Matched(20));
        var silent = new FakeViewer(new NoMatch());
        _catalog.Load(new ViewerModule("rich", rich));
        _catalog.Load(new ViewerModule("picture", picture));
        _catalog.Load(new ViewerModule("text", text));
        _catalog.Load(new ViewerModule("silent", silent));

        ViewResult result = await new FileViewing(_catalog).OpenAsTextAsync(path, CancellationToken.None);

        ViewOpened opened = Assert.IsType<ViewOpened>(result.Value);
        Assert.IsType<TextView>(opened.Content.Value);
        Assert.Equal(["text", "files"], opened.ModuleIds);
        Assert.True(image.Disposed);   // what was opened and is not text is let go
        Assert.Single(rich.Opened);
        Assert.Empty(silent.Opened);
    }

    [Fact]
    public async Task AsTextWithNoViewerGivingTextIsNoViewer()
    {
        VfsPath path = _files.Add("/notes.md", Encoding.UTF8.GetBytes("# hello"));
        _catalog.Load(new ViewerModule("rich", new FakeViewer(new Matched(80), () => new RichTextView(new RichDocument("Markdown", 7, [])))));

        ViewResult result = await new FileViewing(_catalog).OpenAsTextAsync(path, CancellationToken.None);

        Assert.Equal(new NoViewer(path), result.Value);
    }

    [Fact]
    public async Task AsTextAFailureOfTheViewerIsTheAnswer()
    {
        VfsPath path = _files.Add("/notes.txt", Encoding.UTF8.GetBytes("hello"));
        _catalog.Load(new ViewerModule("text", new FakeViewer(new Matched(60), () => new Denied(path))));

        ViewResult result = await new FileViewing(_catalog).OpenAsTextAsync(path, CancellationToken.None);

        Assert.Equal(new Denied(path), result.Value);
    }

    [Fact]
    public async Task OnATieTheFirstRegisteredViewerWins()
    {
        VfsPath path = _files.Add("/a.txt", [65]);
        var first = new FakeViewer(new Matched(60));
        var second = new FakeViewer(new Matched(60));
        _catalog.Load(new ViewerModule("first", first));
        _catalog.Load(new ViewerModule("second", second));

        ViewResult result = await new FileViewing(_catalog).OpenAsync(path, CancellationToken.None);

        Assert.Equal("first", Assert.IsType<ViewOpened>(result.Value).ModuleIds[0]);
    }

    [Fact]
    public async Task NoMatchingViewerIsAnOutcomeNotAnError()
    {
        VfsPath path = _files.Add("/a.bin", [0, 1, 2]);
        _catalog.Load(new ViewerModule("text", new FakeViewer(new NoMatch())));

        ViewResult result = await new FileViewing(_catalog).OpenAsync(path, CancellationToken.None);

        Assert.Equal(new NoViewer(path), result.Value);
    }

    [Fact]
    public async Task WithNoViewerLoadedNothingIsRead()
    {
        VfsPath path = _files.Add("/a.txt", [65]);

        ViewResult result = await new FileViewing(_catalog).OpenAsync(path, CancellationToken.None);

        Assert.Equal(new NoViewer(path), result.Value);
        Assert.Equal(0, _files.BytesRead);
    }

    [Fact]
    public async Task AFolderIsNotViewed()
    {
        VfsPath path = _files.AddFolder("/src");
        var viewer = new FakeViewer(new Matched(60));
        _catalog.Load(new ViewerModule("text", viewer));

        ViewResult result = await new FileViewing(_catalog).OpenAsync(path, CancellationToken.None);

        Assert.Equal(new NotAFile(path), result.Value);
        Assert.Empty(viewer.Probes);
    }

    [Fact]
    public async Task AFileInsideAnArchiveDependsOnEveryProviderOnTheWay()
    {
        var inner = new ByteFiles("zip");
        VfsPath archive = _files.Add("/a.zip", [1]);
        VfsPath path = inner.Add("/notes.txt", [65]) with { Container = new VfsContainer(archive) };
        _catalog.Load(new FakeModule("archives", inner));
        _catalog.Load(new ViewerModule("text", new FakeViewer(new Matched(60))));

        ViewResult result = await new FileViewing(_catalog).OpenAsync(path, CancellationToken.None);

        Assert.Equal(["text", "archives", "files"], Assert.IsType<ViewOpened>(result.Value).ModuleIds);
    }

    [Fact]
    public async Task AMissingFileIsReportedAsSuch()
    {
        var viewer = new FakeViewer(new Matched(60));
        _catalog.Load(new ViewerModule("text", viewer));
        VfsPath path = new(_files.Scheme, "/gone.txt");

        ViewResult result = await new FileViewing(_catalog).OpenAsync(path, CancellationToken.None);

        Assert.Equal(new NotFound(path), result.Value);
    }

    [Fact]
    public async Task APathNobodyServesHasNoProvider()
    {
        _catalog.Load(new ViewerModule("text", new FakeViewer(new Matched(60))));
        VfsPath path = new("nowhere", "/a.txt");

        ViewResult result = await new FileViewing(_catalog).OpenAsync(path, CancellationToken.None);

        Assert.Equal(new NoProvider(path), result.Value);
    }

    [Fact]
    public async Task ViewersSeeTheNameLengthAndOnlyTheHeadOfALargeFile()
    {
        byte[] content = new byte[100_000];
        content.AsSpan().Fill((byte)'x');
        VfsPath path = _files.Add("/dir/big.log", content);
        var viewer = new FakeViewer(new Matched(60));
        _catalog.Load(new ViewerModule("text", viewer));

        await new FileViewing(_catalog).OpenAsync(path, CancellationToken.None);

        ViewerProbe probe = Assert.Single(viewer.Probes);
        Assert.Equal("big.log", probe.FileName);
        Assert.Equal(100_000, probe.Length);
        Assert.Equal(ViewerProbe.HeadLength, viewer.LastHead.Length);
        Assert.False(probe.IsWholeFile);
        Assert.Equal(ViewerProbe.HeadLength, _files.BytesRead);
        Assert.Equal(0, _files.OpenHandles);
    }

    [Fact]
    public async Task ASmallFileIsSeenWhole()
    {
        VfsPath path = _files.Add("/a.txt", Encoding.UTF8.GetBytes("short"));
        var viewer = new FakeViewer(new Matched(60));
        _catalog.Load(new ViewerModule("text", viewer));

        await new FileViewing(_catalog).OpenAsync(path, CancellationToken.None);

        Assert.Equal("short"u8.ToArray(), viewer.LastHead);
        Assert.True(Assert.Single(viewer.Probes).IsWholeFile);
    }

    [Fact]
    public async Task AnUnloadedModulesViewerIsNoLongerOffered()
    {
        VfsPath path = _files.Add("/a.txt", [65]);
        var viewer = new FakeViewer(new Matched(60));
        _catalog.Load(new ViewerModule("text", viewer));

        _catalog.Unload("text");
        ViewResult result = await new FileViewing(_catalog).OpenAsync(path, CancellationToken.None);

        Assert.Equal(new NoViewer(path), result.Value);
        Assert.Empty(viewer.Probes);
    }

    [Fact]
    public async Task CancellingBeforeOpeningOpensNothing()
    {
        VfsPath path = _files.Add("/a.txt", [65]);
        var viewer = new FakeViewer(new Matched(60));
        _catalog.Load(new ViewerModule("text", viewer));

        ViewResult result = await new FileViewing(_catalog).OpenAsync(path, new CancellationToken(canceled: true));

        Assert.IsType<Cancelled>(result.Value);
        Assert.Empty(viewer.Opened);
    }
}
