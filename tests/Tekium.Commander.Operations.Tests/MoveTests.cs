using Xunit;

namespace Tekium.Commander.Operations.Tests;

public sealed class MoveTests
{
    private readonly MemoryFileSystem _fs = new();
    private readonly Engine _engine;

    public MoveTests()
    {
        _engine = new Engine(_fs);
        _fs.AddDirectory("/vol1");
        _fs.AddDirectory("/vol1/src");
        _fs.AddDirectory("/vol1/dst");
        _fs.AddDirectory("/vol2");
    }

    [Fact]
    public async Task OnOneVolumeAFolderMovesWithOneRename()
    {
        _fs.AddDirectory("/vol1/src/d");
        _fs.AddFile("/vol1/src/d/a.txt", "a");

        OperationReport report = await _engine.MoveAsync(_fs, "/vol1/dst", "/vol1/src/d");

        Assert.Equal(["/vol1/", "/vol1/dst/", "/vol1/dst/d/", "/vol1/dst/d/a.txt", "/vol1/src/", "/vol2/"], _fs.Tree());
        Assert.DoesNotContain(_fs.Calls, c => c.StartsWith("create ", StringComparison.Ordinal));
        Assert.IsType<UndoMove>(Assert.Single(report.Journal.Steps).Value);
    }

    [Fact]
    public async Task AcrossVolumesItCopiesThenDeletesTheSource()
    {
        _fs.AddDirectory("/vol1/src/d");
        _fs.AddFile("/vol1/src/d/a.txt", "a");
        _fs.AddFile("/vol1/src/d/b.txt", "b");

        OperationReport report = await _engine.MoveAsync(_fs, "/vol2", "/vol1/src/d");

        Assert.Empty(report.Failed);
        Assert.Equal(["/vol1/", "/vol1/dst/", "/vol1/src/", "/vol2/", "/vol2/d/", "/vol2/d/a.txt", "/vol2/d/b.txt"], _fs.Tree());
    }

    [Fact]
    public async Task TheSourceStaysWhenItsCopyFails()
    {
        _fs.AddDirectory("/vol1/src/d");
        _fs.AddFile("/vol1/src/d/a.txt", "a");
        _fs.AddFile("/vol1/src/d/b.txt", "b");
        _fs.FailOn(MemoryOp.Read, "/vol1/src/d/b.txt", MemoryFault.Failed);

        OperationReport report = await _engine.MoveAsync(_fs, "/vol2", "/vol1/src/d");

        Assert.Equal("/vol1/src/d/b.txt", Assert.Single(report.Failed).Path.Path);
        Assert.Equal("b", _fs.Content("/vol1/src/d/b.txt"));
        Assert.False(_fs.Exists("/vol1/src/d/a.txt"));
        Assert.Equal("a", _fs.Content("/vol2/d/a.txt"));
        Assert.True(_fs.Exists("/vol1/src/d"));   // still holds b.txt
    }

    [Fact]
    public async Task WhenTheSourceCannotBeDeletedBothCopiesStay()
    {
        _fs.AddFile("/vol1/src/a.txt", "a");
        _fs.FailOn(MemoryOp.Delete, "/vol1/src/a.txt", MemoryFault.Denied);

        OperationReport report = await _engine.MoveAsync(_fs, "/vol2", "/vol1/src/a.txt");

        Assert.IsType<Abstractions.Listing.Denied>(Assert.Single(report.Failed).Error.Value);
        Assert.Equal("a", _fs.Content("/vol1/src/a.txt"));
        Assert.Equal("a", _fs.Content("/vol2/a.txt"));
        Assert.IsType<UndoCreatedFile>(Assert.Single(report.Journal.Steps).Value);
    }

    [Fact]
    public async Task MovingOntoAnExistingFileAsksAndCanOverwrite()
    {
        _fs.AddFile("/vol1/src/a.txt", "new");
        _fs.AddFile("/vol1/dst/a.txt", "old");
        _engine.Observer.Answer(Core.Transfers.ConflictAction.Overwrite);

        OperationReport report = await _engine.MoveAsync(_fs, "/vol1/dst", "/vol1/src/a.txt");

        Assert.Equal("new", _fs.Content("/vol1/dst/a.txt"));
        Assert.False(_fs.Exists("/vol1/src/a.txt"));
        Assert.Equal(NotUndoableReason.Overwritten, Assert.Single(report.Journal.Lost).Reason);
    }

    [Fact]
    public async Task MovingAFolderOntoAnExistingFolderMergesAndRemovesTheEmptiedSource()
    {
        _fs.AddDirectory("/vol1/src/d");
        _fs.AddFile("/vol1/src/d/new.txt", "n");
        _fs.AddDirectory("/vol1/dst/d");
        _fs.AddFile("/vol1/dst/d/kept.txt", "k");

        await _engine.MoveAsync(_fs, "/vol1/dst", "/vol1/src/d");

        Assert.Equal(["/vol1/", "/vol1/dst/", "/vol1/dst/d/", "/vol1/dst/d/kept.txt", "/vol1/dst/d/new.txt", "/vol1/src/", "/vol2/"], _fs.Tree());
    }
}
