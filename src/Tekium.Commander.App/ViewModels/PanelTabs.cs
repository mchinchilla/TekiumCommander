using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Settings;

namespace Tekium.Commander.App.ViewModels;

/// <summary>
/// One side's tabs (docs/adr/0041): each tab is a panel of its own, with its history, marks and order; one of them is
/// on screen. There is always at least one. Which side is active is the window's business, not this one's.
/// </summary>
internal sealed partial class PanelTabs : ObservableObject
{
    public PanelTabs(PanelViewModel first)
    {
        ArgumentNullException.ThrowIfNull(first);
        Tabs.Add(first);
        Current = first;
        first.IsCurrentTab = true;
    }

    /// <summary>In the order they show.</summary>
    public ObservableCollection<PanelViewModel> Tabs { get; } = [];

    /// <summary>The tab on screen.</summary>
    [ObservableProperty]
    public partial PanelViewModel Current { get; private set; }

    /// <summary>The strip of tabs shows only then: one tab needs none, and costs the first frame nothing.</summary>
    [ObservableProperty]
    public partial bool HasSeveral { get; private set; }

    /// <summary>Puts <paramref name="tab"/> right after the current one, or after all of them; it does not show it.</summary>
    public void Insert(PanelViewModel tab, bool last = false)
    {
        ArgumentNullException.ThrowIfNull(tab);
        Tabs.Insert(last ? Tabs.Count : Tabs.IndexOf(Current) + 1, tab);
        HasSeveral = true;
    }

    /// <summary>Puts a tab that comes from the other side at <paramref name="index"/>, or last past the end; it does not show it.</summary>
    public void InsertAt(PanelViewModel tab, int index)
    {
        ArgumentNullException.ThrowIfNull(tab);
        Tabs.Insert(Math.Clamp(index, 0, Tabs.Count), tab);
        HasSeveral = true;
    }

    /// <summary>
    /// Puts <paramref name="tab"/> before the tab now at <paramref name="before"/>, or last when that is the count. The
    /// one on screen stays on screen.
    /// </summary>
    /// <returns>Whether the order changed.</returns>
    public bool Move(PanelViewModel tab, int before)
    {
        int from = Tabs.IndexOf(tab);
        if (from < 0)
        {
            return false;   // closed while it was dragged
        }

        int to = Math.Clamp(before > from ? before - 1 : before, 0, Tabs.Count - 1);
        if (to == from)
        {
            return false;
        }

        Tabs.Move(from, to);
        return true;
    }

    /// <summary>Restored tabs around the current one (docs/adr/0041): <paramref name="before"/> it, then <paramref name="after"/> it.</summary>
    public void Surround(IReadOnlyList<PanelViewModel> before, IReadOnlyList<PanelViewModel> after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        for (int i = 0; i < before.Count; i++)
        {
            Tabs.Insert(i, before[i]);
        }

        foreach (PanelViewModel tab in after)
        {
            Tabs.Add(tab);
        }

        HasSeveral = Tabs.Count > 1;
    }

    /// <summary>Shows <paramref name="tab"/>, one of these.</summary>
    public void Select(PanelViewModel tab)
    {
        if (!Tabs.Contains(tab))
        {
            throw new ArgumentException("Not a tab of this side.", nameof(tab));
        }

        Current.IsCurrentTab = false;
        Current = tab;
        tab.IsCurrentTab = true;
    }

    /// <summary>The tab <paramref name="step"/> places from the current one, round the ends.</summary>
    public PanelViewModel Neighbour(int step)
    {
        int count = Tabs.Count;
        return Tabs[(((Tabs.IndexOf(Current) + step) % count) + count) % count];
    }

    /// <summary>
    /// Takes <paramref name="tab"/> out; if it was on screen the one after it shows, or the one before at the end. The last
    /// tab is never removed.
    /// </summary>
    /// <returns>Whether it was removed; the caller disposes it.</returns>
    public bool Remove(PanelViewModel tab)
    {
        int index = Tabs.IndexOf(tab);
        if (index < 0 || Tabs.Count == 1)
        {
            return false;
        }

        if (ReferenceEquals(tab, Current))
        {
            Select(Tabs[index + 1 < Tabs.Count ? index + 1 : index - 1]);
        }

        Tabs.RemoveAt(index);
        tab.IsCurrentTab = false;
        HasSeveral = Tabs.Count > 1;
        return true;
    }

    /// <summary>What settings.json keeps: every tab that has a location, and which one shows.</summary>
    public SavedTabs? Saved()
    {
        var locations = new List<VfsPath>(Tabs.Count);
        int current = 0;
        foreach (PanelViewModel tab in Tabs)
        {
            if (tab.Path.Scheme is null)
            {
                continue;   // never listed anything yet
            }

            if (ReferenceEquals(tab, Current))
            {
                current = tab.HasPlace ? locations.Count : Math.Max(locations.Count - 1, 0);
            }

            // Found files are not kept (docs/adr/0060): their tab comes back at the folder searched. A list no longer
            // held has no folder to come back at.
            if (tab.HasPlace)
            {
                locations.Add(tab.Place);
            }
        }

        return locations.Count == 0 ? null : new SavedTabs(locations, current);
    }
}
