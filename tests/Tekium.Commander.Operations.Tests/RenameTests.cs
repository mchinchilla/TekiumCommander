using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

/// <summary>Shift+F6 (docs/adr/0053): one entry, a new name in its folder, never replacing, undone by Ctrl+Z.</summary>
public sealed class RenameTests
{
    private readonly MemoryFileSystem _fs = new();
    private readonly Engine _engine;

    public RenameTests()
    {
        _engine = new Engine(_fs);
        _fs.AddDirectory("/vol1");
        _fs.AddFile("/vol1/a.txt", "a");
        _fs.AddFile("/vol1/b.txt", "b");
        _fs.AddDirectory("/vol1/d");
        _fs.AddFile("/vol1/d/inner.txt", "inner");
    }

    [Fact]
    public async Task AFileGetsItsNewNameAndUndoGivesTheOldOneBack()
    {
        string[] before = _fs.Tree();

        OperationReport renamed = await RenameAsync("/vol1/a.txt", "/vol1/renamed.txt");

        Assert.Equal(1, renamed.Done);
        Assert.Empty(renamed.Failed);
        Assert.Equal("a", _fs.Content("/vol1/renamed.txt"));
        Assert.False(_fs.Exists("/vol1/a.txt"));

        OperationReport undo = await _engine.RunAsync(new UndoRequest(renamed.Journal));

        Assert.Empty(undo.Failed);
        Assert.Equal(before, _fs.Tree());
    }

    [Fact]
    public async Task AFolderIsRenamedWithWhatItHolds()
    {
        OperationReport renamed = await RenameAsync("/vol1/d", "/vol1/e");

        Assert.Empty(renamed.Failed);
        Assert.Equal("inner", _fs.Content("/vol1/e/inner.txt"));
        Assert.False(_fs.Exists("/vol1/d"));
    }

    [Fact]
    public async Task ATakenNameIsRefusedAndBothEntriesStayAsTheyWere()
    {
        string[] before = _fs.Tree();

        OperationReport renamed = await RenameAsync("/vol1/a.txt", "/vol1/b.txt");

        ItemFailed failed = Assert.Single(renamed.Failed);
        Assert.IsType<AlreadyExists>(failed.Error.Value);
        Assert.Equal(0, renamed.Done);
        Assert.True(renamed.Journal.IsEmpty);
        Assert.Equal(before, _fs.Tree());
    }

    /// <summary>Where names ignore case, the new name is "taken" by the entry itself: still a rename, and undoable.</summary>
    [Fact]
    public async Task OnlyTheCaseChangesWhereNamesIgnoreCase()
    {
        var fs = new MemoryFileSystem(caseSensitive: false);
        var engine = new Engine(fs);
        fs.AddDirectory("/vol1");
        fs.AddFile("/vol1/readme.md", "r");

        OperationReport renamed = await engine.RunAsync(new RenameRequest(fs.Path("/vol1/readme.md"), fs.Path("/vol1/README.md")));

        Assert.Empty(renamed.Failed);
        Assert.Equal(["/vol1/", "/vol1/README.md"], fs.Tree());
        OperationReport undo = await engine.RunAsync(new UndoRequest(renamed.Journal));
        Assert.Empty(undo.Failed);
        Assert.Equal(["/vol1/", "/vol1/readme.md"], fs.Tree());
    }

    /// <summary>A provider that cannot rename within itself fails: a new name is never made by copying and deleting.</summary>
    [Fact]
    public async Task ACrossDeviceAnswerFailsWithoutCopying()
    {
        _fs.AddDirectory("/vol2");

        OperationReport renamed = await RenameAsync("/vol1/a.txt", "/vol2/a.txt");

        ItemFailed failed = Assert.Single(renamed.Failed);
        Assert.IsType<Failed>(failed.Error.Value);
        Assert.Equal("a", _fs.Content("/vol1/a.txt"));
        Assert.False(_fs.Exists("/vol2/a.txt"));
        Assert.DoesNotContain(_fs.Calls, c => c.StartsWith("create ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARefusalIsReported()
    {
        _fs.FailOn(MemoryOp.Rename, "/vol1/a.txt", MemoryFault.Denied);

        OperationReport renamed = await RenameAsync("/vol1/a.txt", "/vol1/c.txt");

        Assert.IsType<Denied>(Assert.Single(renamed.Failed).Error.Value);
        Assert.Equal("a", _fs.Content("/vol1/a.txt"));
    }

    [Fact]
    public async Task CancelledBeforeItRanNothingChanges()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        OperationReport renamed = await _engine.CancellableAsync(new RenameRequest(_fs.Path("/vol1/a.txt"), _fs.Path("/vol1/c.txt")), cancelled.Token);

        Assert.Equal(OperationEnd.Cancelled, renamed.End);
        Assert.Empty(renamed.Failed);
        Assert.True(_fs.Exists("/vol1/a.txt"));
    }

    [Fact]
    public async Task WhereNothingCanBeWrittenItIsRefused()
    {
        var engine = new Engine(new ReadOnlyProvider());
        VfsPath source = new("ro", "/a.txt");

        OperationReport renamed = await engine.RunAsync(new RenameRequest(source, new VfsPath("ro", "/b.txt")));

        Assert.IsType<NotWritable>(Assert.Single(renamed.Failed).Error.Value);
    }

    private Task<OperationReport> RenameAsync(string source, string target) =>
        _engine.RunAsync(new RenameRequest(_fs.Path(source), _fs.Path(target)));
}
