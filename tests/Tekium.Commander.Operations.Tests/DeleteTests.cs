using Tekium.Commander.Abstractions;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

public sealed class DeleteTests
{
    private readonly MemoryFileSystem _fs = new();
    private readonly Engine _engine;

    public DeleteTests()
    {
        _engine = new Engine(_fs);
        _fs.AddDirectory("/d");
        _fs.AddDirectory("/d/sub");
        _fs.AddFile("/d/sub/a.txt", "a");
        _fs.AddFile("/d/b.txt", "b");
        _fs.AddDirectory("/elsewhere");
        _fs.AddFile("/elsewhere/precious.txt", "keep");
    }

    [Fact]
    public async Task PermanentDeleteRemovesTheTreeAndIsNotUndoable()
    {
        OperationReport report = await Delete(permanent: true, "/d");

        Assert.Equal(["/elsewhere/", "/elsewhere/precious.txt"], _fs.Tree());
        Assert.Equal(NotUndoableReason.DeletedPermanently, Assert.Single(report.Journal.Lost).Reason);
    }

    [Fact]
    public async Task ALinkIsDeletedNeverWhatItPointsTo()
    {
        _fs.AddLink("/d/to-elsewhere", toDirectory: true);

        await Delete(permanent: true, "/d");

        Assert.Equal("keep", _fs.Content("/elsewhere/precious.txt"));
        Assert.DoesNotContain(_fs.Calls, c => c.Contains("/elsewhere", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AFolderStaysWhenSomethingInsideCouldNotBeDeleted()
    {
        _fs.FailOn(MemoryOp.Delete, "/d/sub/a.txt", MemoryFault.Locked);

        OperationReport report = await Delete(permanent: true, "/d");

        Assert.Equal("/d/sub/a.txt", Assert.Single(report.Failed).Path.Path);
        Assert.Equal(["/d/", "/d/sub/", "/d/sub/a.txt", "/elsewhere/", "/elsewhere/precious.txt"], _fs.Tree());
    }

    [Fact]
    public async Task TrashMovesTheEntryWholeAndUndoRestoresIt()
    {
        OperationReport report = await Delete(permanent: false, "/d");

        Assert.Equal(["/elsewhere/", "/elsewhere/precious.txt"], _fs.Tree());
        Assert.Equal(1, _fs.TrashCount);

        OperationReport undone = await _engine.RunAsync(new UndoRequest(report.Journal));

        Assert.Empty(undone.Failed);
        Assert.Equal(["/d/", "/d/b.txt", "/d/sub/", "/d/sub/a.txt", "/elsewhere/", "/elsewhere/precious.txt"], _fs.Tree());
    }

    [Fact]
    public async Task WithoutATrashNothingIsDeleted()
    {
        var plain = new NoTrashProvider(_fs);
        var engine = new Engine(plain);

        OperationReport report = await engine.RunAsync(new DeleteRequest([new VfsPath(plain.Scheme, "/d")], Permanent: false));

        Assert.IsType<TrashUnavailable>(Assert.Single(report.Failed).Error.Value);
        Assert.True(_fs.Exists("/d/sub/a.txt"));
    }

    [Fact]
    public async Task AVolumeWithoutATrashIsReportedAndOnlyItsEntriesStay()
    {
        _fs.VolumesWithoutTrash.Add("/d");

        OperationReport report = await Delete(permanent: false, "/d", "/elsewhere/precious.txt");

        ItemFailed failed = Assert.Single(report.Failed);
        Assert.Equal(_fs.Path("/d"), failed.Path);
        Assert.IsType<TrashUnavailable>(failed.Error.Value);
        Assert.True(_fs.Exists("/d/sub/a.txt"));
        Assert.False(_fs.Exists("/elsewhere/precious.txt"));
        Assert.Equal(1, _fs.TrashCount);
    }

    private Task<OperationReport> Delete(bool permanent, params string[] items) =>
        _engine.RunAsync(new DeleteRequest(Engine.Paths(_fs, items), permanent));
}
