using Xunit;

namespace Tekium.Commander.Operations.Tests;

public sealed class UndoTests
{
    private readonly MemoryFileSystem _fs = new();
    private readonly Engine _engine;

    public UndoTests()
    {
        _engine = new Engine(_fs);
        _fs.AddDirectory("/vol1");
        _fs.AddDirectory("/vol1/src");
        _fs.AddDirectory("/vol1/src/d");
        _fs.AddFile("/vol1/src/d/a.txt", "a");
        _fs.AddFile("/vol1/src/d/b.txt", "b");
        _fs.AddDirectory("/vol1/dst");
        _fs.AddDirectory("/vol2");
    }

    [Fact]
    public async Task UndoingACopyRemovesWhatItCreated()
    {
        string[] before = _fs.Tree();
        OperationReport copy = await _engine.CopyAsync(_fs, "/vol1/dst", "/vol1/src/d");

        OperationReport undo = await _engine.RunAsync(new UndoRequest(copy.Journal));

        Assert.Empty(undo.Failed);
        Assert.Empty(undo.Skipped);
        Assert.Equal(before, _fs.Tree());
    }

    [Fact]
    public async Task UndoNeverRemovesAFileEditedAfterTheCopy()
    {
        OperationReport copy = await _engine.CopyAsync(_fs, "/vol1/dst", "/vol1/src/d");
        _fs.AddFile("/vol1/dst/d/a.txt", "edited later", lastWriteUtcTicks: 999);

        OperationReport undo = await _engine.RunAsync(new UndoRequest(copy.Journal));

        Assert.Equal("edited later", _fs.Content("/vol1/dst/d/a.txt"));
        Assert.False(_fs.Exists("/vol1/dst/d/b.txt"));
        Assert.Contains(undo.Skipped, s => s.Reason == SkipReason.ChangedSince && s.Path.Path == "/vol1/dst/d/a.txt");
        Assert.Contains(undo.Skipped, s => s.Reason == SkipReason.NoLongerEmpty && s.Path.Path == "/vol1/dst/d");
    }

    [Fact]
    public async Task UndoingAMoveAcrossVolumesPutsEverythingBack()
    {
        string[] before = _fs.Tree();
        OperationReport move = await _engine.MoveAsync(_fs, "/vol2", "/vol1/src/d");
        Assert.False(_fs.Exists("/vol1/src/d"));

        OperationReport undo = await _engine.RunAsync(new UndoRequest(move.Journal));

        Assert.Empty(undo.Failed);
        Assert.Equal(before, _fs.Tree());
    }

    [Fact]
    public async Task UndoingAMoveOnOneVolumeRenamesBack()
    {
        string[] before = _fs.Tree();
        OperationReport move = await _engine.MoveAsync(_fs, "/vol1/dst", "/vol1/src/d");

        await _engine.RunAsync(new UndoRequest(move.Journal));

        Assert.Equal(before, _fs.Tree());
    }

    [Fact]
    public async Task UndoDoesNotOverwriteWhatTookTheOriginalPlace()
    {
        OperationReport move = await _engine.MoveAsync(_fs, "/vol1/dst", "/vol1/src/d/a.txt");
        _fs.AddFile("/vol1/src/d/a.txt", "new tenant");

        OperationReport undo = await _engine.RunAsync(new UndoRequest(move.Journal));

        Assert.Equal(SkipReason.PlaceTaken, Assert.Single(undo.Skipped).Reason);
        Assert.Equal("new tenant", _fs.Content("/vol1/src/d/a.txt"));
        Assert.Equal("a", _fs.Content("/vol1/dst/a.txt"));
    }

    [Fact]
    public async Task UndoReportsWhatCannotBeUndone()
    {
        _fs.AddFile("/vol1/dst/a.txt", "old");
        _engine.Observer.Answer(Core.Transfers.ConflictAction.Overwrite);
        OperationReport copy = await _engine.CopyAsync(_fs, "/vol1/dst", "/vol1/src/d/a.txt");

        OperationReport undo = await _engine.RunAsync(new UndoRequest(copy.Journal));

        NotUndoable lost = Assert.Single(undo.NotUndone);
        Assert.Equal(("/vol1/dst/a.txt", NotUndoableReason.Overwritten), (lost.Path.Path, lost.Reason));
        Assert.Equal("a", _fs.Content("/vol1/dst/a.txt"));
    }

    [Fact]
    public async Task UndoingACreatedFolderRemovesIt()
    {
        OperationReport made = await _engine.RunAsync(new CreateDirectoryRequest(_fs.Path("/vol1/new")));
        Assert.True(_fs.Exists("/vol1/new"));

        await _engine.RunAsync(new UndoRequest(made.Journal));

        Assert.False(_fs.Exists("/vol1/new"));
    }
}
