using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Core.Transfers;
using Xunit;

namespace Tekium.Commander.Core.Tests.Transfers;

public sealed class ConflictPolicyTests
{
    private static readonly long Older = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
    private static readonly long Newer = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;

    private readonly ConflictPolicy _policy = new();

    [Fact]
    public void AsksWhenNothingWasDecidedForAll() =>
        Assert.IsType<AskUser>(_policy.Decide(File("/t/a", Older, 1), File("/s/a", Newer, 2)).Value);

    [Fact]
    public void SameFileIsRefusedWhateverTheRule()
    {
        _policy.Answer(new ConflictAnswer(ConflictAction.Overwrite, ForAll: true), File("/t/x", Older, 9), File("/s/x", Newer, 8));

        Assert.IsType<SameEntry>(_policy.Decide(File("/t/a", Older, 5), File("/s/A", Older, 5)).Value);
    }

    [Fact]
    public void FolderOntoFolderMerges() =>
        Assert.IsType<MergeDirectories>(_policy.Decide(Folder("/t/d", 1), Folder("/s/d", 2)).Value);

    [Theory]
    [InlineData(FileEntryKind.File, FileEntryKind.Directory)]
    [InlineData(FileEntryKind.Directory, FileEntryKind.File)]
    [InlineData(FileEntryKind.SymbolicLink, FileEntryKind.Directory)]
    public void DifferentKindsAreNeverOverwritten(FileEntryKind existing, FileEntryKind incoming)
    {
        _policy.Answer(new ConflictAnswer(ConflictAction.Overwrite, ForAll: true), File("/t/x", Older, 9), File("/s/x", Newer, 8));

        Assert.IsType<KindMismatch>(_policy.Decide(Entry("/t/a", existing, 1), Entry("/s/a", incoming, 2)).Value);
    }

    [Fact]
    public void AnswerForOneDoesNotStick()
    {
        ConflictDecision first = _policy.Answer(new ConflictAnswer(ConflictAction.Overwrite, ForAll: false), File("/t/a", Older, 1), File("/s/a", Newer, 2));

        Assert.IsType<OverwriteExisting>(first.Value);
        Assert.IsType<AskUser>(_policy.Decide(File("/t/b", Older, 3), File("/s/b", Newer, 4)).Value);
    }

    [Theory]
    [InlineData(ConflictAction.Overwrite, typeof(OverwriteExisting))]
    [InlineData(ConflictAction.Skip, typeof(SkipIncoming))]
    [InlineData(ConflictAction.Rename, typeof(RenameIncoming))]
    [InlineData(ConflictAction.Cancel, typeof(CancelOperation))]
    public void AnswerForAllAppliesToTheNextConflicts(ConflictAction action, Type expected)
    {
        _policy.Answer(new ConflictAnswer(action, ForAll: true), File("/t/a", Older, 1), File("/s/a", Newer, 2));

        Assert.IsType(expected, _policy.Decide(File("/t/b", Older, 3), File("/s/b", Newer, 4)).Value);
    }

    [Fact]
    public void OverwriteOlderComparesTheTimes()
    {
        _policy.Answer(new ConflictAnswer(ConflictAction.OverwriteOlder, ForAll: true), File("/t/a", Older, 1), File("/s/a", Newer, 2));

        Assert.IsType<OverwriteExisting>(_policy.Decide(File("/t/b", Older, 3), File("/s/b", Newer, 4)).Value);
        Assert.IsType<SkipIncoming>(_policy.Decide(File("/t/c", Newer, 5), File("/s/c", Older, 6)).Value);
        Assert.IsType<SkipIncoming>(_policy.Decide(File("/t/d", Older, 7), File("/s/d", Older, 8)).Value);
    }

    [Fact]
    public void UnknownIdentityIsNotTheSameFile() =>
        Assert.IsType<AskUser>(_policy.Decide(File("/t/a", Older, null), File("/s/a", Older, null)).Value);

    private static EntrySnapshot File(string path, long lastWrite, ulong? id) =>
        new(VfsPath.Local(path), FileEntryKind.File, FileEntryAttributes.None, 10, lastWrite, null, id is { } i ? new EntryIdentity(1, i) : null);

    private static EntrySnapshot Folder(string path, ulong id) => Entry(path, FileEntryKind.Directory, id);

    private static EntrySnapshot Entry(string path, FileEntryKind kind, ulong id) =>
        new(VfsPath.Local(path), kind, FileEntryAttributes.None, 0, Older, null, new EntryIdentity(1, id));
}
