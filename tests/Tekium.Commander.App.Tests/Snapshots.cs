using Avalonia.Controls;
using Avalonia.Headless;

namespace Tekium.Commander.App.Tests;

/// <summary>Set TEKIUM_SNAPSHOT_DIR to save rendered frames as PNG, to look at the UI without launching it.</summary>
internal static class Snapshots
{
    public static void Save(Window window, string name)
    {
        string? directory = Environment.GetEnvironmentVariable("TEKIUM_SNAPSHOT_DIR");
        if (string.IsNullOrEmpty(directory))
        {
            return;
        }

        Directory.CreateDirectory(directory);
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Join(directory, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }
}
