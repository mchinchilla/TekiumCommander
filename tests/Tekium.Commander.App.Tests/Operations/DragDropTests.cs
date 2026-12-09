using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.Views;
using Tekium.Commander.Core.Settings;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.App.Tests.Operations;

/// <summary>
/// Drag and drop on the real window (docs/adr/0058): rows dropped on the other panel are copied after the F5 question,
/// into the folder row under the pointer when there is one; never back where they are; folders dropped on the bar are
/// kept as favorites where they land. The drop side only: the OS starts a real drag, which headless has not.
/// </summary>
public sealed class DragDropTests
{
    [Fact]
    public Task RowsDroppedOnTheOtherPanelAreCopiedAfterTheUsualQuestion() => UiThread.Run(async () =>
    {
        (MemoryFileSystem fs, WindowHarness harness) = await OpenAsync();
        using WindowHarness _ = harness;

        using DataTransfer data = Dragged(harness, "a.txt");
        Drop(harness.Window, Middle(harness.Window.RightPanel.RowsList, harness.Window), data);

        DialogWindow target = await DialogAsync(harness.Window);
        Assert.Equal("mem:///dst", target.FindControl<TextBox>("InputBox")!.Text);
        Press(target, PhysicalKey.Enter);
        await WindowHarness.Until(() => !harness.Operations.IsBusy);
        await harness.Operations.Settled;

        Assert.Equal("a", fs.Content("/dst/a.txt"));
        Assert.Equal("a", fs.Content("/src/a.txt"));
        Assert.Contains(harness.ViewModel.Right.Rows, row => row.Name == "a.txt");
        Assert.Same(harness.ViewModel.Right, harness.ViewModel.Active);
    });

    [Fact]
    public Task ShiftMovesAndAFolderRowUnderThePointerIsTheTarget() => UiThread.Run(async () =>
    {
        (MemoryFileSystem fs, WindowHarness harness) = await OpenAsync();
        using WindowHarness _ = harness;

        using DataTransfer data = Dragged(harness, "a.txt");
        ListBoxItem sub = Row(harness.Window.RightPanel, "sub");
        Drop(harness.Window, sub.TranslatePoint(new Point(sub.Bounds.Width / 2, sub.Bounds.Height / 2), harness.Window)!.Value, data, RawInputModifiers.Shift);

        DialogWindow target = await DialogAsync(harness.Window);
        Assert.Equal("mem:///dst/sub", target.FindControl<TextBox>("InputBox")!.Text);
        Press(target, PhysicalKey.Enter);
        await WindowHarness.Until(() => !harness.Operations.IsBusy);
        await harness.Operations.Settled;

        Assert.Equal("a", fs.Content("/dst/sub/a.txt"));
        Assert.False(fs.Exists("/src/a.txt"));
    });

    [Fact]
    public Task DroppingRowsBackWhereTheyAreAsksNothing() => UiThread.Run(async () =>
    {
        (MemoryFileSystem fs, WindowHarness harness) = await OpenAsync();
        using WindowHarness _ = harness;

        using DataTransfer data = Dragged(harness, "a.txt");
        Drop(harness.Window, Middle(harness.Window.LeftPanel.RowsList, harness.Window), data);
        await harness.Operations.Settled;

        Assert.Empty(harness.Window.OwnedWindows);
        Assert.False(fs.Exists("/dst/a.txt"));
    });

    [Fact]
    public Task AFolderDroppedOnTheBarIsKeptWhereItLandsAndAFileIsNot() => UiThread.Run(async () =>
    {
        (MemoryFileSystem fs, WindowHarness harness) = await OpenAsync(AppSettings.Default with { FavoritesBar = true });
        using WindowHarness _ = harness;
        Control bar = harness.Window.FindControl<Control>("FavoritesBar")!;
        Point onBar = bar.TranslatePoint(new Point(bar.Bounds.Width / 2, bar.Bounds.Height / 2), harness.Window)!.Value;

        using (DataTransfer file = Dragged(harness, "a.txt"))
        {
            Drop(harness.Window, onBar, file);
        }

        Assert.Empty(harness.ViewModel.Settings.Favorites);

        using (DataTransfer folder = Dragged(harness, "docs"))
        {
            Drop(harness.Window, onBar, folder);
        }

        Assert.Equal([fs.Path("/src/docs")], harness.ViewModel.Settings.Favorites.Select(favorite => favorite.Location));
    });

    private static async Task<(MemoryFileSystem Fs, WindowHarness Harness)> OpenAsync(AppSettings? settings = null)
    {
        var fs = new MemoryFileSystem();
        fs.AddDirectory("/src");
        fs.AddDirectory("/src/docs");
        fs.AddDirectory("/dst");
        fs.AddDirectory("/dst/sub");
        fs.AddFile("/src/a.txt", "a");
        var harness = new WindowHarness(fs, fs.Path("/src"), settings);
        await harness.ShowAsync();
        await harness.ViewModel.Left.Completed;
        await harness.ViewModel.Right.LoadAsync(fs.Path("/dst"));
        await harness.ViewModel.Right.Completed;
        Dispatcher.UIThread.RunJobs();
        harness.Window.UpdateLayout();
        return (fs, harness);
    }

    /// <summary>What a drag of the left panel's row <paramref name="name"/> carries inside the app.</summary>
    private static DataTransfer Dragged(WindowHarness harness, string name)
    {
        int index = -1;
        for (int i = 0; i < harness.ViewModel.Left.Rows.Count; i++)
        {
            if (harness.ViewModel.Left.Rows[i].Name == name)
            {
                index = i;
            }
        }

        DraggedEntries entries = harness.ViewModel.Left.DragSelection(index)!;
        var item = new DataTransferItem();
        item.Set(DraggedEntries.Format, entries);
        var data = new DataTransfer();
        data.Add(item);
        return data;
    }

    private static void Drop(Window window, Point at, DataTransfer data, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        DragDropEffects allowed = DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link;
        window.DragDrop(at, RawDragEventType.DragEnter, data, allowed, modifiers);
        window.DragDrop(at, RawDragEventType.DragOver, data, allowed, modifiers);
        window.DragDrop(at, RawDragEventType.Drop, data, allowed, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private static ListBoxItem Row(FilePanel panel, string name)
    {
        panel.UpdateLayout();
        return panel.RowsList.GetVisualDescendants().OfType<ListBoxItem>().Single(item => item.DataContext is FileRow row && row.Name == name);
    }

    /// <summary>Below the last row: the panel's own folder, not a row's.</summary>
    private static Point Middle(Control control, Window window) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height - 8), window)!.Value;

    private static async Task<DialogWindow> DialogAsync(Window owner)
    {
        await WindowHarness.Until(() => owner.OwnedWindows.Count == 1 && owner.OwnedWindows[0].IsVisible);
        return Assert.IsType<DialogWindow>(owner.OwnedWindows[0]);
    }

    private static void Press(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        if (window.IsVisible)
        {
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
        }
    }
}
