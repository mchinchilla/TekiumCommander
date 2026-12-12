using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.App.Operations;
using Tekium.Commander.Core.Transfers;

namespace Tekium.Commander.App.Tests.Operations;

/// <summary>Answers every question from a script and records what was asked. An unscripted question is a test bug.</summary>
internal sealed class ScriptedPrompts : IOperationPrompts
{
    public Queue<string?> Targets { get; } = new();

    public Queue<string?> FolderNames { get; } = new();

    public Queue<string?> PackTargets { get; } = new();

    public Queue<UnpackChoice?> UnpackTargets { get; } = new();

    public Queue<bool> Deletes { get; } = new();

    public Queue<ConflictAnswer> Conflicts { get; } = new();

    public bool QuitWhileBusy { get; set; }

    /// <summary>Every question, in order, as "kind detail".</summary>
    public List<string> Asked { get; } = [];

    public List<IReadOnlyList<string>> Reports { get; } = [];

    /// <summary>The token the last conflict question was given: cancelled means the dialog was told to close.</summary>
    public CancellationToken LastConflictToken { get; private set; }

    /// <summary>Holds the conflict answer until set, so a test can act while an operation waits on the user.</summary>
    public TaskCompletionSource? ConflictGate { get; set; }

    public Task<string?> AskTargetAsync(TransferKind kind, int count, string suggestion, string? problem)
    {
        Asked.Add($"target {kind} {count} {suggestion} {problem}".TrimEnd());
        return Task.FromResult(Next(Targets));
    }

    public Task<string?> AskPackAsync(int count, string suggestion, IReadOnlyList<PackFormat> formats, int format, string? problem)
    {
        Asked.Add($"pack {count} {suggestion} {formats[format].Suffix} {problem}".TrimEnd());
        return Task.FromResult(Next(PackTargets));
    }

    public Task<UnpackChoice?> AskUnpackAsync(int count, string suggestion, bool folderPerArchive, string? problem)
    {
        Asked.Add($"unpack {count} {suggestion} {folderPerArchive} {problem}".TrimEnd());
        return Task.FromResult(Next(UnpackTargets));
    }

    /// <summary>Every test result shown, in order.</summary>
    public List<IReadOnlyList<string>> TestResults { get; } = [];

    public List<IReadOnlyList<string>> CompareResults { get; } = [];

    public Task ShowCompareResultAsync(IReadOnlyList<string> lines)
    {
        Asked.Add("compare result");
        CompareResults.Add(lines);
        return Task.CompletedTask;
    }

    public Task ShowTestResultAsync(IReadOnlyList<string> lines)
    {
        Asked.Add("test result");
        TestResults.Add(lines);
        return Task.CompletedTask;
    }

    public Task<string?> AskFolderNameAsync()
    {
        Asked.Add("folder");
        return Task.FromResult(Next(FolderNames));
    }

    public Queue<string?> NewNames { get; } = new();

    public Task<string?> AskNewNameAsync(string current, int selected, string? problem)
    {
        Asked.Add($"rename {current} {selected} {problem}".TrimEnd());
        return Task.FromResult(Next(NewNames));
    }

    public Queue<MarkChoice?> MarkPatterns { get; } = new();

    public Queue<string?> FavoriteNames { get; } = new();

    public Task<string?> AskFavoriteNameAsync(string current)
    {
        Asked.Add($"favorite {current}");
        return Task.FromResult(Next(FavoriteNames));
    }

    public Task<MarkChoice?> AskMarkPatternAsync(bool mark, string suggestion, bool folders)
    {
        Asked.Add($"{(mark ? "mark" : "unmark")} {suggestion} {folders}");
        return Task.FromResult(Next(MarkPatterns));
    }

    public Task<bool> ConfirmDeleteAsync(DeleteKind kind, int count)
    {
        Asked.Add($"delete {kind} {count}");
        return Task.FromResult(Next(Deletes));
    }

    public async Task<ConflictAnswer> AskConflictAsync(EntrySnapshot existing, EntrySnapshot incoming, CancellationToken cancellationToken)
    {
        Asked.Add($"conflict {existing.Path.Path}");
        LastConflictToken = cancellationToken;
        if (ConflictGate is { } gate)
        {
            await gate.Task;
        }

        return Next(Conflicts);
    }

    public Task ShowReportAsync(IReadOnlyList<string> lines)
    {
        Reports.Add(lines);
        return Task.CompletedTask;
    }

    public Task<bool> ConfirmQuitWhileBusyAsync()
    {
        Asked.Add("quit");
        return Task.FromResult(QuitWhileBusy);
    }

    private static T Next<T>(Queue<T> answers) =>
        answers.TryDequeue(out T? answer) ? answer : throw new InvalidOperationException("Unscripted question.");
}
