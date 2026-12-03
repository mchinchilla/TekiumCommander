using System.Globalization;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Core.Transfers;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

/// <summary>
/// Several files of one operation at once (docs/adr/0024): never more than the width, the journal still undoes
/// everything, questions one at a time, and a stop ends every file in flight without leaving a temporary file. Gates,
/// not sleeps: the tests wait for files to arrive at a gate, never for time to pass.
/// </summary>
public sealed class ParallelTests
{
    private const int Width = 8;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly MemoryFileSystem _fs = new();
    private readonly Engine _engine;

    public ParallelTests()
    {
        _engine = new Engine(_fs) { Width = Width };
        _fs.AddDirectory("/src");
        _fs.AddDirectory("/dst");
    }

    [Fact]
    public async Task FilesRunUpToTheWidthAtOnceAndNoMore()
    {
        string[] names = Files("/src", 20);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _fs.CreateGate = gate.Task;

        Task<OperationReport> copying = _engine.CopyAsync(_fs, "/dst", names);
        await UntilAsync(() => _fs.AtCreateGate == Width);
        Assert.False(copying.IsCompleted);
        gate.SetResult();
        OperationReport report = await copying;

        Assert.Equal(OperationEnd.Completed, report.End);
        Assert.Equal(20, report.Done);
        Assert.Equal(Width, _fs.PeakCreates);
        AssertCopied(names);
    }

    [Fact]
    public async Task WidthOneIsOneFileAtATime()
    {
        string[] names = Files("/src", 20);
        _fs.YieldOnCreate = true;
        _engine.Width = 1;

        OperationReport report = await _engine.CopyAsync(_fs, "/dst", names);

        Assert.Equal(20, report.Done);
        Assert.Equal(1, _fs.PeakCreates);
    }

    /// <summary>
    /// At width 1 nothing overlaps a file in flight, not even the next folder's work: a provider that tolerates one
    /// call at a time is never given two.
    /// </summary>
    [Fact]
    public async Task WidthOneStartsNoFolderWhileAFileIsInFlight()
    {
        Files("/src", 1);
        Files("/src/d", 1);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _fs.CreateGate = gate.Task;
        _engine.Width = 1;

        Task<OperationReport> copying = _engine.CopyAsync(_fs, "/dst", "/src/f00.txt", "/src/d");
        await UntilAsync(() => _fs.AtCreateGate == 1);
        string[] meanwhile = [.. _fs.Calls];   // the walk is waiting for the file: nothing writes them now

        gate.SetResult();
        OperationReport report = await copying;

        Assert.DoesNotContain("mkdir /dst/d", meanwhile);
        Assert.Equal(OperationEnd.Completed, report.End);
        Assert.Equal(2, report.Done);
    }

    /// <summary>A folder is in the journal before its files, so undo removes the files first, then the folder.</summary>
    [Fact]
    public async Task ACopiedTreeIsUndoneCompletely()
    {
        Tree("/src/top");
        _fs.OverlapCreates = true;
        string[] before = _fs.Tree();

        OperationReport copied = await _engine.CopyAsync(_fs, "/dst", "/src/top");
        Assert.Equal(OperationEnd.Completed, copied.End);
        Assert.Empty(copied.Failed);
        Assert.True(_fs.PeakCreates > 1);
        OperationReport undone = await _engine.RunAsync(new UndoRequest(copied.Journal));

        Assert.Equal(OperationEnd.Completed, undone.End);
        Assert.Empty(undone.Failed);
        Assert.Empty(undone.Skipped);
        Assert.Equal(before, _fs.Tree());
    }

    /// <summary>Across file systems a move copies and deletes: the source folder goes only after all its files.</summary>
    [Fact]
    public async Task AMovedTreeIsUndoneCompletely()
    {
        var other = new MemoryFileSystem("far");
        var engine = new Engine(_fs, other) { Width = Width };
        other.AddDirectory("/dst");
        Tree("/src/top");
        _fs.YieldOnCreate = other.OverlapCreates = true;
        string[] before = _fs.Tree();

        OperationReport moved = await engine.RunAsync(new MoveRequest([_fs.Path("/src/top")], other.Path("/dst")));
        Assert.Equal(OperationEnd.Completed, moved.End);
        Assert.Empty(moved.Failed);
        Assert.False(_fs.Exists("/src/top"));
        Assert.True(other.PeakCreates > 1);
        OperationReport undone = await engine.RunAsync(new UndoRequest(moved.Journal));

        Assert.Empty(undone.Failed);
        Assert.Equal(before, _fs.Tree());
        Assert.Equal(["/dst/"], other.Tree());
    }

    [Fact]
    public async Task AMoveKeepsTheSourceFolderOfAFileThatFailed()
    {
        var other = new MemoryFileSystem("far");
        var engine = new Engine(_fs, other) { Width = Width };
        other.AddDirectory("/dst");
        string[] names = Files("/src/top", 12);
        other.YieldOnCreate = true;
        _fs.FailOn(MemoryOp.Read, "/src/top/f05.txt", MemoryFault.Failed);

        OperationReport moved = await engine.RunAsync(new MoveRequest([_fs.Path("/src/top")], other.Path("/dst")));

        ItemFailed failed = Assert.Single(moved.Failed);
        Assert.Equal("/src/top/f05.txt", failed.Path.Path);
        Assert.Equal(["/src/", "/src/top/", "/src/top/f05.txt"], _fs.Tree().Where(p => p.StartsWith("/src", StringComparison.Ordinal)));
        Assert.Equal(names.Length - 1, other.Tree().Count(p => p.StartsWith("/dst/top/f", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task QuestionsComeOneAtATime()
    {
        string[] names = Files("/src", 10);
        Conflicts(names);
        for (int i = 0; i < names.Length; i++)
        {
            _engine.Observer.Answer(ConflictAction.Skip);
        }

        OperationReport report = await _engine.CopyAsync(_fs, "/dst", names);

        Assert.Equal(10, _engine.Observer.Asked.Count);
        Assert.Equal(1, _engine.Observer.PeakAsking);
        Assert.Equal(10, report.Skipped.Count);
    }

    /// <summary>The files waiting for their turn to ask take the answer given for all: asked once.</summary>
    [Fact]
    public async Task AnAnswerForAllCoversTheQuestionsWaiting()
    {
        string[] names = Files("/src", 10);
        Conflicts(names);
        _engine.Observer.Answer(ConflictAction.Overwrite, forAll: true);

        OperationReport report = await _engine.CopyAsync(_fs, "/dst", names);

        Assert.Single(_engine.Observer.Asked);
        Assert.Equal(10, report.Done);
        AssertCopied(names);
    }

    /// <summary>
    /// The other files wait at a gate that never opens while the question is asked: only the stop the answer causes
    /// ends them, and no file starts after it.
    /// </summary>
    /// <summary>
    /// Files from different folders with the same name, all in flight before any lands: each pre-check saw the name
    /// free, and the rename that never replaces picks the winner. Renaming the others for all gives each its own name.
    /// </summary>
    [Fact]
    public async Task FilesRacingForOneNameAreAllRenamedApart()
    {
        string[] names = SameName(6);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _fs.CreateGate = gate.Task;
        _engine.Observer.Answer(ConflictAction.Rename, forAll: true);

        Task<OperationReport> copying = _engine.CopyAsync(_fs, "/dst", names);
        await UntilAsync(() => _fs.AtCreateGate == names.Length);
        gate.SetResult();
        OperationReport report = await copying;

        Assert.Equal(names.Length, report.Done);
        Assert.Empty(report.Failed);
        string[] landed = [.. _fs.Tree().Where(p => p.StartsWith("/dst/", StringComparison.Ordinal) && p != "/dst/")];
        Assert.Equal(names.Length, landed.Length);
        Assert.Equal(names.Select(n => "content of " + n).Order(StringComparer.Ordinal), landed.Select(_fs.Content).Order(StringComparer.Ordinal));
        AssertNoTemporaries();
    }

    /// <summary>The same race answered "skip" one by one: one question per loser, the winner intact.</summary>
    [Fact]
    public async Task FilesRacingForOneNameAskOncePerLoser()
    {
        string[] names = SameName(6);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _fs.CreateGate = gate.Task;
        for (int i = 1; i < names.Length; i++)
        {
            _engine.Observer.Answer(ConflictAction.Skip);
        }

        Task<OperationReport> copying = _engine.CopyAsync(_fs, "/dst", names);
        await UntilAsync(() => _fs.AtCreateGate == names.Length);
        gate.SetResult();
        OperationReport report = await copying;

        Assert.Equal(1, report.Done);
        Assert.Equal(names.Length - 1, report.Skipped.Count);
        Assert.Equal(names.Length - 1, _engine.Observer.Asked.Count);
        Assert.StartsWith("content of /src/", _fs.Content("/dst/x.txt"), StringComparison.Ordinal);
        AssertNoTemporaries();
    }

    [Fact]
    public async Task CancelInAQuestionStopsTheOtherFilesWithoutTemporaries()
    {
        string[] names = Files("/src", 20);
        Conflicts([names[0]]);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _fs.CreateGate = gate.Task;
        _engine.Observer.Answer(ConflictAction.Cancel);

        OperationReport report;
        try
        {
            report = await _engine.CopyAsync(_fs, "/dst", names).WaitAsync(Patience, TestContext.Current.CancellationToken);
        }
        finally
        {
            gate.TrySetResult();   // a failing run must not leave files waiting
        }

        Assert.Equal(OperationEnd.Cancelled, report.End);
        Assert.Equal(0, report.Done);
        Assert.True(_fs.PeakCreates <= Width - 1, "A file started after the stop.");
        AssertNoTemporaries();
    }

    [Fact]
    public async Task ALostConnectionWithManyFilesInFlightIsReportedOnce()
    {
        string[] names = Files("/src", 20);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _fs.CreateGate = gate.Task;
        foreach (string name in names)
        {
            _fs.FailOn(MemoryOp.Read, name, MemoryFault.Unavailable);   // after the create, past the gate
        }

        Task<OperationReport> copying = _engine.CopyAsync(_fs, "/dst", names);
        await UntilAsync(() => _fs.AtCreateGate == Width);
        gate.SetResult();
        OperationReport report = await copying;

        Assert.Equal(OperationEnd.Interrupted, report.End);
        Assert.IsType<Unavailable>(Assert.Single(report.Failed).Error.Value);
        Assert.Equal(Width, _fs.PeakCreates);
        AssertNoTemporaries();
    }

    [Fact]
    public async Task CancellingWithFilesInFlightEndsThemAll()
    {
        string[] names = Files("/src", 20);
        _fs.CreateGate = new TaskCompletionSource().Task;   // never opens: only the cancel ends the files
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        Task<OperationReport> copying = _engine.CancellableAsync(new CopyRequest(Engine.Paths(_fs, names), _fs.Path("/dst")), cancel.Token);
        await UntilAsync(() => _fs.AtCreateGate == Width);
        await cancel.CancelAsync();
        OperationReport report = await copying;

        Assert.Equal(OperationEnd.Cancelled, report.End);
        Assert.Equal(0, report.Done);
        Assert.Equal(Width, _fs.PeakCreates);
        Assert.Equal(["/dst/"], _fs.Tree().Where(p => p.StartsWith("/dst", StringComparison.Ordinal)));
    }

    private string[] Files(string folder, int count)
    {
        _fs.AddDirectory(folder);
        string[] names = new string[count];
        for (int i = 0; i < count; i++)
        {
            names[i] = string.Create(CultureInfo.InvariantCulture, $"{folder}/f{i:00}.txt");
            _fs.AddFile(names[i], "content of " + names[i]);
        }

        return names;
    }

    /// <summary>One file named x.txt in each of <paramref name="count"/> folders.</summary>
    private string[] SameName(int count)
    {
        string[] names = new string[count];
        for (int i = 0; i < count; i++)
        {
            string folder = string.Create(CultureInfo.InvariantCulture, $"/src/s{i}");
            _fs.AddDirectory(folder);
            names[i] = folder + "/x.txt";
            _fs.AddFile(names[i], "content of " + names[i]);
        }

        return names;
    }

    /// <summary>Three levels, files at each.</summary>
    private void Tree(string root)
    {
        Files(root, 6);
        Files(root + "/a", 6);
        Files(root + "/a/deep", 6);
        Files(root + "/b", 6);
    }

    /// <summary>The same names already in /dst, older.</summary>
    private void Conflicts(string[] names)
    {
        foreach (string name in names)
        {
            _fs.AddFile("/dst" + name["/src".Length..], "old", lastWriteUtcTicks: 1);
        }
    }

    private void AssertCopied(string[] names)
    {
        foreach (string name in names)
        {
            Assert.Equal("content of " + name, _fs.Content("/dst" + name["/src".Length..]));
        }

        AssertNoTemporaries();
    }

    private void AssertNoTemporaries() =>
        Assert.DoesNotContain(_fs.Tree(), p => p.Contains("/.tekium-", StringComparison.Ordinal));

    private static async Task UntilAsync(Func<bool> condition)
    {
        long start = TimeProvider.System.GetTimestamp();
        while (!condition())
        {
            Assert.True(TimeProvider.System.GetElapsedTime(start) < Patience, "The files never arrived at the gate.");
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }
    }
}
