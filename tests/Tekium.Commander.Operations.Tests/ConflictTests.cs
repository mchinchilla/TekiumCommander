using System.Globalization;
using Tekium.Commander.Core.Transfers;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

public sealed class ConflictTests
{
    private const long Old = 100;
    private const long New = 200;

    private readonly MemoryFileSystem _fs = new();
    private readonly Engine _engine;

    public ConflictTests()
    {
        _engine = new Engine(_fs);
        _fs.AddDirectory("/src");
        _fs.AddDirectory("/dst");
    }

    /// <summary>
    /// PLAN.md §5, M3 done-when: a bulk copy with conflicts, resolved, loses no file. Every source file ends up in the
    /// target with the right content, every target-only file is untouched, the source is untouched, and no temporary
    /// file survives.
    /// </summary>
    [Fact]
    public async Task BulkCopyWithConflictsLosesNoFile()
    {
        var expected = new Dictionary<string, string>();
        for (int i = 0; i < 60; i++)
        {
            string name = string.Create(CultureInfo.InvariantCulture, $"f{i:00}.txt");
            string folder = i % 3 == 0 ? "/src/deep/er" : i % 3 == 1 ? "/src/deep" : "/src";
            _fs.AddDirectory("/src/deep");
            _fs.AddDirectory("/src/deep/er");
            string source = $"{folder}/{name}";
            string target = "/dst" + source["/src".Length..];
            long sourceTime = i % 2 == 0 ? New : Old;
            _fs.AddFile(source, "source " + name, lastWriteUtcTicks: sourceTime);
            expected[target] = "source " + name;

            if (i % 4 == 0)
            {
                // A conflict. The older side loses under "overwrite older".
                _fs.AddDirectory("/dst/deep");
                _fs.AddDirectory("/dst/deep/er");
                long targetTime = sourceTime == New ? Old : New;
                _fs.AddFile(target, "target " + name, lastWriteUtcTicks: targetTime);
                expected[target] = targetTime < sourceTime ? "source " + name : "target " + name;
            }
        }

        _fs.AddFile("/dst/only-here.txt", "mine");
        expected["/dst/only-here.txt"] = "mine";
        string[] sourceBefore = [.. _fs.Tree().Where(p => p.StartsWith("/src", StringComparison.Ordinal))];
        _engine.Observer.Answer(ConflictAction.OverwriteOlder, forAll: true);

        OperationReport report = await _engine.CopyAsync(_fs, "/dst", "/src/deep", "/src/f02.txt", "/src/f05.txt", "/src/f08.txt", "/src/f11.txt", "/src/f14.txt", "/src/f17.txt", "/src/f20.txt", "/src/f23.txt", "/src/f26.txt", "/src/f29.txt", "/src/f32.txt", "/src/f35.txt", "/src/f38.txt", "/src/f41.txt", "/src/f44.txt", "/src/f47.txt", "/src/f50.txt", "/src/f53.txt", "/src/f56.txt", "/src/f59.txt");

        Assert.Equal(OperationEnd.Completed, report.End);
        Assert.Empty(report.Failed);
        Assert.Single(_engine.Observer.Asked);   // "for all": asked once
        foreach ((string target, string content) in expected)
        {
            Assert.True(_fs.Exists(target), target);
            Assert.Equal(content, _fs.Content(target));
        }

        Assert.Equal(sourceBefore, _fs.Tree().Where(p => p.StartsWith("/src", StringComparison.Ordinal)));
        Assert.DoesNotContain(_fs.Tree(), p => p.Contains(".tekium-", StringComparison.Ordinal));
        Assert.All(report.Skipped, s => Assert.Equal(SkipReason.ConflictSkipped, s.Reason));
        Assert.Equal(60, report.Done + report.Skipped.Count);
    }

    /// <summary>
    /// Nothing at the target, the usual case: the check before copying asks only whether the name leads anywhere
    /// (resolve), never for the full entry, which a remote provider pays dearly (docs/adr/0023 §6).
    /// </summary>
    [Fact]
    public async Task NothingAtTheTargetIsCheckedWithoutAStat()
    {
        _fs.AddFile("/src/a.txt", "new");

        OperationReport report = await _engine.CopyAsync(_fs, "/dst", "/src/a.txt");

        Assert.Equal(1, report.Done);
        int created = _fs.Calls.FindIndex(c => c.StartsWith("create ", StringComparison.Ordinal));
        List<string> before = _fs.Calls[..created];
        Assert.Contains("resolve /dst/a.txt", before);
        Assert.DoesNotContain("stat /dst/a.txt", before);
        Assert.Empty(_engine.Observer.Asked);
    }

    /// <summary>
    /// A link to nothing at the target: resolving does not see it, so it is met when the copy is renamed into place,
    /// which never replaces. Then it is what any link there is to an incoming file, another kind, skipped as before;
    /// only now after the data is copied, and the temporary copy does not stay behind.
    /// </summary>
    [Fact]
    public async Task ALinkToNothingAtTheTargetIsStillSkippedAsAnotherKind()
    {
        _fs.AddFile("/src/a.txt", "new");
        _fs.AddLink("/dst/a.txt", toDirectory: false, "/dst/missing");

        OperationReport report = await _engine.CopyAsync(_fs, "/dst", "/src/a.txt");

        Assert.Equal(SkipReason.KindMismatch, Assert.Single(report.Skipped).Reason);
        Assert.Empty(report.Failed);
        Assert.Equal(0, report.Done);
        Assert.Contains("stat /dst/a.txt", _fs.Calls);
        Assert.DoesNotContain(_fs.Tree(), p => p.Contains(".tekium-", StringComparison.Ordinal));
        Assert.Equal(["/dst/", "/dst/a.txt"], _fs.Tree().Where(p => p.StartsWith("/dst", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task SkipKeepsTheExistingFile()
    {
        _fs.AddFile("/src/a.txt", "new");
        _fs.AddFile("/dst/a.txt", "old");
        _engine.Observer.Answer(ConflictAction.Skip);

        OperationReport report = await _engine.CopyAsync(_fs, "/dst", "/src/a.txt");

        Assert.Equal("old", _fs.Content("/dst/a.txt"));
        Assert.Equal(SkipReason.ConflictSkipped, Assert.Single(report.Skipped).Reason);
        Assert.DoesNotContain(_fs.Calls, c => c.StartsWith("create ", StringComparison.Ordinal));   // asked before copying
    }

    [Fact]
    public async Task OverwriteReplacesAtomicallyAndIsNotUndoable()
    {
        _fs.AddFile("/src/a.txt", "new");
        _fs.AddFile("/dst/a.txt", "old");
        _engine.Observer.Answer(ConflictAction.Overwrite);

        OperationReport report = await _engine.CopyAsync(_fs, "/dst", "/src/a.txt");

        Assert.Equal("new", _fs.Content("/dst/a.txt"));
        Assert.Contains(_fs.Calls, c => c.EndsWith(" /dst/a.txt Replace", StringComparison.Ordinal));
        Assert.Equal(NotUndoableReason.Overwritten, Assert.Single(report.Journal.Lost).Reason);
        Assert.Empty(report.Journal.Steps);
    }

    [Fact]
    public async Task AFailedOverwriteLeavesTheOldFileIntact()
    {
        _fs.AddFile("/src/a.txt", "new content that fails");
        _fs.AddFile("/dst/a.txt", "old");
        _fs.FailOn(MemoryOp.Read, "/src/a.txt", MemoryFault.Failed);
        _engine.Observer.Answer(ConflictAction.Overwrite);

        OperationReport report = await _engine.CopyAsync(_fs, "/dst", "/src/a.txt");

        Assert.Single(report.Failed);
        Assert.Equal("old", _fs.Content("/dst/a.txt"));
        Assert.Equal(["/dst/", "/dst/a.txt"], _fs.Tree().Where(p => p.StartsWith("/dst", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task RenameFindsTheNextFreeName()
    {
        _fs.AddFile("/src/a.txt", "third");
        _fs.AddFile("/dst/a.txt", "first");
        _fs.AddFile("/dst/a (2).txt", "second");
        _engine.Observer.Answer(ConflictAction.Rename);

        await _engine.CopyAsync(_fs, "/dst", "/src/a.txt");

        Assert.Equal("first", _fs.Content("/dst/a.txt"));
        Assert.Equal("second", _fs.Content("/dst/a (2).txt"));
        Assert.Equal("third", _fs.Content("/dst/a (3).txt"));
    }

    [Fact]
    public async Task CancelStopsBeforeTouchingTheRest()
    {
        _fs.AddFile("/src/a.txt", "a");
        _fs.AddFile("/src/b.txt", "b");
        _fs.AddFile("/dst/a.txt", "old a");
        _engine.Observer.Answer(ConflictAction.Cancel);

        OperationReport report = await _engine.CopyAsync(_fs, "/dst", "/src/a.txt", "/src/b.txt");

        Assert.Equal(OperationEnd.Cancelled, report.End);
        Assert.Equal("old a", _fs.Content("/dst/a.txt"));
        Assert.False(_fs.Exists("/dst/b.txt"));
    }

    [Fact]
    public async Task AFileThatAppearsDuringTheCopyIsAConflictNotAnOverwrite()
    {
        _fs.AddFile("/src/a.txt", "mine");
        _fs.BeforeCall = call =>
        {
            if (call.StartsWith("rename ", StringComparison.Ordinal) && !_fs.Exists("/dst/a.txt"))
            {
                _fs.AddFile("/dst/a.txt", "someone else's");
            }
        };
        _engine.Observer.Answer(ConflictAction.Rename);

        OperationReport report = await _engine.CopyAsync(_fs, "/dst", "/src/a.txt");

        Assert.Equal("someone else's", _fs.Content("/dst/a.txt"));
        Assert.Equal("mine", _fs.Content("/dst/a (2).txt"));
        Assert.Single(_engine.Observer.Asked);
        Assert.DoesNotContain(_fs.Tree(), p => p.Contains(".tekium-", StringComparison.Ordinal));
        Assert.Equal(1, report.Done);
    }

    [Fact]
    public async Task FolderOntoFolderMergesWithoutAsking()
    {
        _fs.AddDirectory("/src/d");
        _fs.AddFile("/src/d/new.txt", "n");
        _fs.AddDirectory("/dst/d");
        _fs.AddFile("/dst/d/kept.txt", "k");

        OperationReport report = await _engine.CopyAsync(_fs, "/dst", "/src/d");

        Assert.Empty(_engine.Observer.Asked);
        Assert.Equal(["/dst/", "/dst/d/", "/dst/d/kept.txt", "/dst/d/new.txt"], _fs.Tree().Where(p => p.StartsWith("/dst", StringComparison.Ordinal)));
        Assert.DoesNotContain(report.Journal.Steps, s => s.Value is UndoCreatedDirectory);
    }

    [Fact]
    public async Task AFileIsNeverWrittenOverAFolder()
    {
        _fs.AddFile("/src/d", "a file named d");
        _fs.AddDirectory("/dst/d");
        _fs.AddFile("/dst/d/inside.txt", "keep");

        OperationReport report = await _engine.CopyAsync(_fs, "/dst", "/src/d");

        Assert.Equal(SkipReason.KindMismatch, Assert.Single(report.Skipped).Reason);
        Assert.Equal("keep", _fs.Content("/dst/d/inside.txt"));
    }

    [Fact]
    public async Task CaseInsensitiveVolumeSeesTheConflict()
    {
        var fs = new MemoryFileSystem(caseSensitive: false);
        var engine = new Engine(fs);
        fs.AddDirectory("/src");
        fs.AddDirectory("/dst");
        fs.AddFile("/src/Readme.md", "new");
        fs.AddFile("/dst/README.md", "old");
        engine.Observer.Answer(ConflictAction.Skip);

        await engine.CopyAsync(fs, "/dst", "/src/Readme.md");

        Assert.Single(engine.Observer.Asked);
        Assert.Equal("old", fs.Content("/dst/README.md"));
    }

    [Fact]
    public async Task TheTimeSpentAnsweringIsNotPartOfTheTimeTheOperationTook()
    {
        // The rate shown is bytes over working time: a minute thinking about a question must not make the copy look slow.
        var fs = new MemoryFileSystem();
        fs.AddDirectory("/src");
        fs.AddDirectory("/dst");
        fs.AddFile("/src/a.txt", "new");
        fs.AddFile("/dst/a.txt", "old");
        var clock = new ManualTime();
        var engine = new Engine(fs) { Time = clock };
        engine.Observer.Answer(ConflictAction.Overwrite);
        engine.Observer.OnAsk = () => clock.Now += TimeSpan.FromMinutes(1);

        await engine.CopyAsync(fs, "/dst", "/src/a.txt");

        Assert.Equal("new", fs.Content("/dst/a.txt"));
        Assert.True(engine.Observer.Reports[^1].Elapsed < TimeSpan.FromSeconds(1));
    }

    /// <summary>A clock that moves only when told.</summary>
    private sealed class ManualTime : TimeProvider
    {
        public TimeSpan Now { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Now.Ticks;
    }
}
