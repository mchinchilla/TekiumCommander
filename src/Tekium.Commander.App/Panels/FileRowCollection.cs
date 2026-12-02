using System.Collections;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.App.Panels;

/// <summary>
/// Flat, indexed items source over a <see cref="DirectoryListing"/> (PLAN.md §4.5). Implements non-generic
/// <see cref="IList"/> so Avalonia uses it as is instead of copying it; rows are created on first access and cached,
/// which gives them stable identity for selection. A 100 000-entry directory realizes only the visible rows.
/// Read-only: the panel replaces the whole collection when the directory changes.
/// </summary>
internal sealed class FileRowCollection : IList, IReadOnlyList<FileRow>
{
    private readonly DirectoryListing? _listing;
    private readonly FileRow?[] _rows;

    public FileRowCollection(DirectoryListing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);
        _listing = listing;
        _rows = new FileRow?[listing.Count];
    }

    private FileRowCollection()
    {
        _rows = [];
    }

    public static FileRowCollection Empty { get; } = new();

    public int Count => _rows.Length;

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
                row = new FileRow(_listing!, index);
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

    public int IndexOf(object? value) =>
        value is FileRow row && row.Index < _rows.Length && ReferenceEquals(_rows[row.Index], row) ? row.Index : -1;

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
