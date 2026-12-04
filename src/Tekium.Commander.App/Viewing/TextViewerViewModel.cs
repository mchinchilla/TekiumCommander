using CommunityToolkit.Mvvm.ComponentModel;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Panels;

namespace Tekium.Commander.App.Viewing;

/// <summary>
/// One text file in a viewer window (docs/adr/0035 §6). Lines come in blocks, decoded once and kept while there is
/// room; the file is indexed in the background so the scroll bar grows while the first screen already shows. Every
/// await resumes on the UI thread, so the state needs no lock.
/// </summary>
internal sealed partial class TextViewerViewModel : ObservableObject, IOpenViewer, IAsyncDisposable
{
    /// <summary>Lines read at a time.</summary>
    internal const int BlockSize = 128;

    /// <summary>Blocks kept decoded: a few screens on each side of the one shown.</summary>
    internal const int MaxBlocks = 64;

    /// <summary>A line longer than this is cut: what fits in any window, and a minified file stays cheap.</summary>
    internal const int MaxChars = 4096;

    /// <summary>Spaces per tab stop.</summary>
    internal const int TabWidth = 4;

    /// <summary>Lines indexed per step in the background; each step lets reads in.</summary>
    private const int IndexStep = 50_000;

    /// <summary>The plugin's object: dropped once disposed, so a closed viewer never keeps its plugin loaded.</summary>
    private ITextDocument? _document;
    private readonly RowFormat _format;
    private readonly Action<TextViewerViewModel> _closed;
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<int, string[]> _blocks = [];
    private readonly Queue<int> _blockOrder = new();
    private readonly HashSet<int> _loading = [];
    private readonly List<Task> _running = [];
    private readonly TaskCompletionSource _closedSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? _closing;

    public TextViewerViewModel(ITextDocument document, string name, string location, IReadOnlyList<string> moduleIds, RowFormat format, Action<TextViewerViewModel> closed)
    {
        _document = document;
        _format = format;
        _closed = closed;
        Name = name;
        Location = location;
        ModuleIds = moduleIds;
        EncodingName = document.EncodingName;
        SizeText = format.Size(document.Length);
        LinesText = format.Strings.ViewerStatusCounting(0);
    }

    /// <summary>Some lines arrived: the view draws again.</summary>
    public event EventHandler? LinesArrived;

    /// <summary>The viewer asks its window to close (its plugin is being unloaded).</summary>
    public event EventHandler? CloseRequested;

    public Strings Strings => _format.Strings;

    /// <summary>The file's name: the window's title. Data, never translated.</summary>
    public string Name { get; }

    /// <summary>Where the file is, as the address bar shows it.</summary>
    public string Location { get; }

    /// <summary>The modules whose objects this viewer holds: the viewer's, and the providers' on the way to the file.</summary>
    public IReadOnlyList<string> ModuleIds { get; }

    /// <summary>Whether unloading <paramref name="moduleId"/> must close this viewer first (docs/adr/0035 §7).</summary>
    public bool DependsOn(string moduleId)
    {
        foreach (string id in ModuleIds)
        {
            if (id == moduleId)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>An identifier, shown as it is (invariant 11).</summary>
    public string EncodingName { get; }

    public string SizeText { get; }

    /// <summary>Lines known so far; final once <see cref="IsComplete"/>.</summary>
    [ObservableProperty]
    public partial int LineCount { get; private set; }

    [ObservableProperty]
    public partial bool IsComplete { get; private set; }

    /// <summary>The line count as the footer says it: provisional while indexing.</summary>
    [ObservableProperty]
    public partial string LinesText { get; private set; }

    /// <summary>Why the rest of the file cannot be read, once that happens; null while all is well.</summary>
    [ObservableProperty]
    public partial string? Problem { get; private set; }

    /// <summary>The longest line decoded so far, in characters, tabs expanded: how far the view scrolls sideways.</summary>
    [ObservableProperty]
    public partial int MaxLineLength { get; private set; }

    /// <summary>Done once the document is disposed; pending until then.</summary>
    public Task Closed => _closedSource.Task;

    /// <summary>Starts indexing in the background.</summary>
    public void Start() => Track(IndexAsync());

    /// <summary>
    /// Line <paramref name="index"/> if its block is decoded; otherwise null, and the block is requested:
    /// <see cref="LinesArrived"/> follows.
    /// </summary>
    public string? LineAt(int index)
    {
        if (index < 0 || _closing is not null)
        {
            return string.Empty;
        }

        int block = index / BlockSize;
        if (_blocks.TryGetValue(block, out string[]? lines))
        {
            int offset = index - (block * BlockSize);
            return offset < lines.Length ? lines[offset] : string.Empty;
        }

        if (_loading.Add(block))
        {
            Track(LoadAsync(block));
        }

        return null;
    }

    /// <summary>Asks the window to close; the window then calls <see cref="CloseAsync"/>.</summary>
    public void RequestClose() => CloseRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Stops reading, waits for every read in flight, and disposes the document. Idempotent.</summary>
    public Task CloseAsync() => _closing ??= CloseCoreAsync();

    /// <summary>The same as <see cref="CloseAsync"/>.</summary>
    public ValueTask DisposeAsync() => new(CloseAsync());

    private async Task CloseCoreAsync()
    {
        await _stop.CancelAsync();
        Task[] running;
        lock (_running)
        {
            running = [.. _running];
        }

        await Task.WhenAll(running);
        await _document!.DisposeAsync();
        _document = null;
        _stop.Dispose();
        _blocks.Clear();
        _closed(this);
        _closedSource.SetResult();
    }

    /// <summary>Keeps <paramref name="task"/> until it ends, so closing waits for it. It may end on any thread.</summary>
    private void Track(Task task)
    {
        lock (_running)
        {
            _running.Add(task);
        }

        _ = task.ContinueWith(
            done =>
            {
                lock (_running)
                {
                    _running.Remove(done);
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private async Task IndexAsync()
    {
        int wanted = BlockSize;
        while (!_stop.IsCancellationRequested)
        {
            // On the pool: a local read completes at once, and the whole index would otherwise run on the UI thread.
            ITextDocument document = _document!;
            CancellationToken token = _stop.Token;
            TextIndexResult result = await Task.Run(() => document.IndexAsync(wanted, token).AsTask());
            switch (result)
            {
                case TextIndexed indexed:
                    LineCount = indexed.LineCount;
                    IsComplete = indexed.IsComplete;
                    LinesText = indexed.IsComplete ? Strings.ViewerStatusLines(indexed.LineCount) : Strings.ViewerStatusCounting(indexed.LineCount);
                    if (indexed.IsComplete)
                    {
                        return;
                    }

                    wanted = indexed.LineCount + IndexStep;
                    break;
                case Unreadable unreadable:
                    Problem = ViewProblemText.Unreadable(Strings, unreadable.Reason);
                    return;
                case Unavailable unavailable:
                    Problem = ViewProblemText.Unavailable(Strings, unavailable.Reason);
                    return;
                case Failed failed:
                    Problem = Strings.ErrorFailed(failed.NativeErrorCode);
                    return;
                case Cancelled:
                    return;
            }
        }
    }

    private async Task LoadAsync(int block)
    {
        ITextDocument document = _document!;
        CancellationToken token = _stop.Token;
        TextReadResult result = await Task.Run(() => document.ReadLinesAsync(block * BlockSize, BlockSize, MaxChars, token).AsTask());
        _loading.Remove(block);
        switch (result)
        {
            case LinesRead read:
                if (_closing is not null)
                {
                    return;
                }

                string[] lines = new string[read.Lines.Count];
                int longest = MaxLineLength;
                for (int i = 0; i < lines.Length; i++)
                {
                    lines[i] = ExpandTabs(read.Lines[i]);
                    longest = Math.Max(longest, lines[i].Length);
                }

                Keep(block, lines);
                MaxLineLength = longest;
                LinesArrived?.Invoke(this, EventArgs.Empty);
                break;
            case Unreadable unreadable:
                Problem = ViewProblemText.Unreadable(Strings, unreadable.Reason);
                break;
            case Unavailable unavailable:
                Problem = ViewProblemText.Unavailable(Strings, unavailable.Reason);
                break;
            case Failed failed:
                Problem = Strings.ErrorFailed(failed.NativeErrorCode);
                break;
            case Cancelled:
                break;
        }
    }

    private void Keep(int block, string[] lines)
    {
        _blocks[block] = lines;
        _blockOrder.Enqueue(block);
        while (_blocks.Count > MaxBlocks && _blockOrder.TryDequeue(out int oldest))
        {
            _blocks.Remove(oldest);
        }
    }

    /// <summary>Tabs to spaces at every <see cref="TabWidth"/> columns: the view measures text by character.</summary>
    internal static string ExpandTabs(string line)
    {
        int tab = line.IndexOf('\t', StringComparison.Ordinal);
        if (tab < 0)
        {
            return line;
        }

        var expanded = new System.Text.StringBuilder(line.Length + 16);
        foreach (char c in line)
        {
            if (c == '\t')
            {
                expanded.Append(' ', TabWidth - (expanded.Length % TabWidth));
            }
            else
            {
                expanded.Append(c);
            }
        }

        return expanded.ToString();
    }
}
