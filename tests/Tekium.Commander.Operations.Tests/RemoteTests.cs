using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

/// <summary>
/// The engine with remote file systems (docs/adr/0022): one provider serves many servers, and a server can go away
/// mid-operation. The memory provider stands in for SFTP; it keeps one tree whatever the server, so these tests read
/// what the engine asked of it, not where the bytes landed.
/// </summary>
public sealed class RemoteTests
{
    private readonly MemoryFileSystem _fs = new("sftp");
    private readonly Engine _engine;

    public RemoteTests()
    {
        _engine = new Engine(_fs);
        _fs.AddDirectory("/src");
        _fs.AddDirectory("/dst");
    }

    private static VfsAuthority Server(string host) =>
        VfsAuthority.TryCreate("ana", host, 22, out VfsAuthority? authority) ? authority : throw new InvalidOperationException();

    private VfsPath On(string host, string path) => _fs.Path(path) with { Authority = Server(host) };

    [Fact]
    public async Task AMoveBetweenTwoServersOfOneProviderNeverRenames()
    {
        _fs.AddFile("/src/a.txt", "alpha");

        OperationReport report = await _engine.RunAsync(new MoveRequest([On("one.example", "/src/a.txt")], On("two.example", "/dst")));

        Assert.Equal(OperationEnd.Completed, report.End);
        Assert.Empty(report.Failed);
        Assert.DoesNotContain(_fs.Calls, c => c.StartsWith("rename /src/a.txt ", StringComparison.Ordinal));
        Assert.Contains(_fs.Calls, c => c == "open /src/a.txt");   // copied as bytes, then the source deleted
        Assert.Contains("delete /src/a.txt", _fs.Calls);
    }

    [Fact]
    public async Task AMoveWithinOneServerStillRenames()
    {
        _fs.AddFile("/src/a.txt", "alpha");

        await _engine.RunAsync(new MoveRequest([On("one.example", "/src/a.txt")], On("one.example", "/dst")));

        Assert.Contains("rename /src/a.txt /dst/a.txt NoReplace", _fs.Calls);
    }

    [Fact]
    public async Task UndoingAMoveBetweenTwoServersNeverRenames()
    {
        _fs.AddFile("/src/a.txt", "alpha");
        OperationReport moved = await _engine.RunAsync(new MoveRequest([On("one.example", "/src/a.txt")], On("two.example", "/dst")));
        int before = _fs.Calls.Count;

        OperationReport undone = await _engine.RunAsync(new UndoRequest(moved.Journal));

        Assert.Empty(undone.Failed);
        Assert.DoesNotContain(_fs.Calls.Skip(before), c => c.StartsWith("rename /dst/a.txt /src/a.txt", StringComparison.Ordinal));
        Assert.Contains("open /dst/a.txt", _fs.Calls.Skip(before));
        Assert.Equal("alpha", _fs.Content("/src/a.txt"));
    }

    [Fact]
    public async Task UndoingAMoveWithinOneServerRenamesBack()
    {
        _fs.AddFile("/src/a.txt", "alpha");
        OperationReport moved = await _engine.RunAsync(new MoveRequest([On("one.example", "/src/a.txt")], On("one.example", "/dst")));

        await _engine.RunAsync(new UndoRequest(moved.Journal));

        Assert.Contains("rename /dst/a.txt /src/a.txt NoReplace", _fs.Calls);
    }

    [Fact]
    public async Task ALostConnectionStopsTheOperationAtTheFirstEntry()
    {
        string[] names = ["a.txt", "b.txt", "c.txt", "d.txt", "e.txt"];
        foreach (string name in names)
        {
            _fs.AddFile("/src/" + name, name);
        }

        _fs.FailOn(MemoryOp.OpenRead, "/src/b.txt", MemoryFault.Unavailable);
        var target = new MemoryFileSystem("mem");
        target.AddDirectory("/dst");
        var engine = new Engine(_fs, target);

        OperationReport report = await engine.RunAsync(
            new CopyRequest([.. names.Select(n => On("one.example", "/src/" + n))], target.Path("/dst")));

        Assert.Equal(OperationEnd.Interrupted, report.End);
        ItemFailed failed = Assert.Single(report.Failed);
        Assert.Equal(new Unavailable(On("one.example", "/src/b.txt"), UnavailableReason.ConnectionLost), failed.Error.Value);
        Assert.DoesNotContain(_fs.Calls, c => c.StartsWith("open /src/c.txt", StringComparison.Ordinal) || c.StartsWith("open /src/e.txt", StringComparison.Ordinal));
        Assert.True(target.Exists("/dst/a.txt"));
        Assert.False(target.Exists("/dst/c.txt"));
        Assert.DoesNotContain(target.Tree(), p => p.Contains(".tekium-", StringComparison.Ordinal));
    }
}
