using System.Collections;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Core.Listing;
using Tekium.Commander.Operations;

namespace Tekium.Commander.App.Panels;

/// <summary>
/// Flat, indexed items source over a <see cref="SortedView"/> of a <see cref="DirectoryListing"/> (PLAN.md §4.5),
/// with an optional ".." row first. Implements non-generic <see cref="IList"/> so Avalonia uses it as is instead of
/// copying it; rows are created on first access and cached, which gives them stable identity for selection.
/// A 100 000-entry directory realizes only the visible rows. Read-only: the panel replaces the whole collection.
/// </summary>
internal sealed class FileRowCollection : IList, IReadOnlyList<FileRow>
{
    private readonly DirectoryListing? _listing;
    private readonly SortedView? _view;
    private readonly RowFormat? _format;
    private readonly int _offset;
    private readonly FileRow?[] _rows;
    private readonly IReadOnlySet<string>? _marked;
    private readonly IReadOnlyDictionary<string, FolderSize>? _folderSizes;

    /// <param name="listing">Entries, or null for an empty panel.</param>
    /// <param name="view">Order and filter over <paramref name="listing"/>.</param>
    /// <param name="withParent">Whether a ".." row comes first.</param>
    /// <param name="format">Size and date texts.</param>
    /// <param name="marked">Names marked in the panel; rows created later read it (docs/adr/0014).</param>
    /// <param name="folderSizes">Folders measured with Space, by name; rows created later read it (docs/adr/0057).</param>
    public FileRowCollection(
        DirectoryListing? listing, SortedView? view, bool withParent, RowFormat format, IReadOnlySet<string>? marked = null, IReadOnlyDictionary<string, FolderSize>? folderSizes = null)
    {
        ArgumentNullException.ThrowIfNull(format);
        _marked = marked;
        _folderSizes = folderSizes;
        _listing = listing;
        _view = view;
        _format = format;
        _offset = withParent ? 1 : 0;
        _rows = new FileRow?[_offset + (view?.Count ?? 0)];
    }

    private FileRowCollection()
    {
        _rows = [];
    }

    public static FileRowCollection Empty { get; } = new();

    public int Count => _rows.Length;

    public bool HasParentRow => _offset == 1;

    /// <summary>Rows created so far. Exposed to verify virtualization.</summary>
    public int MaterializedCount { get; private set; }

    public bool IsReadOnly => true;

    public bool IsFixedSize => true;

    bool ICollection.IsSynchronized => false;

    object ICollection.SyncRoot => this;

    public FileRow this[int index]
    {
        get
        {
            FileRow? row = _rows[index];
            if (row is null)
            {
                row = index < _offset
                    ? FileRow.Parent(index)
                    : FileRow.FromListing(index, _listing!, _view!.ListingIndex(index - _offset), _format!, _marked, _folderSizes);
                _rows[index] = row;
                MaterializedCount++;
            }

            return row;
        }
    }

    object? IList.this[int index]
    {
        get => this[index];
        set => throw new NotSupportedException();
    }

    /// <summary>Clears the mark of every row created so far; rows created later read the (now empty) marks.</summary>
    public void UnmarkRealized()
    {
        foreach (FileRow? row in _rows)
        {
            if (row is not null)
            {
                row.IsMarked = false;
            }
        }
    }

    /// <summary>Clears the mark of the row showing <paramref name="name"/>, if it was created; one created later reads the marks.</summary>
    public void UnmarkRealized(string name)
    {
        int index = IndexOfName(name);
        if (index >= 0 && _rows[index] is { } row)
        {
            row.IsMarked = false;
        }
    }

    /// <summary>Makes every row created so far show its mark as the set now has it; rows created later read it anyway.</summary>
    public void RefreshRealizedMarks()
    {
        foreach (FileRow? row in _rows)
        {
            if (row is not null && !row.IsParent)
            {
                row.IsMarked = _marked?.Contains(row.Name) ?? false;
            }
        }
    }

    /// <summary>Shows a folder's measured size on its row, if the row exists yet; one created later reads it anyway.</summary>
    public void ShowFolderSize(string name, string text)
    {
        int index = IndexOfName(name);
        if (index >= 0 && _rows[index] is { } row)
        {
            row.ShowSize(text);
        }
    }

    /// <summary>Row showing <paramref name="name"/>, or -1.</summary>
    public int IndexOfName(string name)
    {
        int index = _view?.IndexOfName(name) ?? -1;
        return index < 0 ? -1 : index + _offset;
    }

    public int IndexOf(object? value) =>
        value is FileRow row && row.RowIndex < _rows.Length && ReferenceEquals(_rows[row.RowIndex], row) ? row.RowIndex : -1;

    public bool Contains(object? value) => IndexOf(value) >= 0;

    public IEnumerator<FileRow> GetEnumerator()
    {
        for (int i = 0; i < _rows.Length; i++)
        {
            yield return this[i];
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    int IList.Add(object? value) => throw new NotSupportedException();

    void IList.Clear() => throw new NotSupportedException();

    void IList.Insert(int index, object? value) => throw new NotSupportedException();

    void IList.Remove(object? value) => throw new NotSupportedException();

    void IList.RemoveAt(int index) => throw new NotSupportedException();

    void ICollection.CopyTo(Array array, int index) => throw new NotSupportedException();
}
