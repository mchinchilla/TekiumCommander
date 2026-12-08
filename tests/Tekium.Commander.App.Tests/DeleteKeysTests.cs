using Avalonia.Input;
using Tekium.Commander.App.Operations;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>Each system's delete keys besides F8 (docs/adr/0055): Finder's on macOS, Explorer's elsewhere.</summary>
public sealed class DeleteKeysTests
{
    [Theory]
    [InlineData(Key.F8, KeyModifiers.None, true, "Trash")]
    [InlineData(Key.F8, KeyModifiers.Shift, false, "Permanent")]
    [InlineData(Key.Back, KeyModifiers.Meta, true, "Trash")]
    [InlineData(Key.Back, KeyModifiers.Meta | KeyModifiers.Alt, true, "Permanent")]
    [InlineData(Key.Delete, KeyModifiers.None, false, "Trash")]
    [InlineData(Key.Delete, KeyModifiers.Shift, false, "Permanent")]
    [InlineData(Key.Back, KeyModifiers.Meta, false, null)]          // the Windows key is no delete key
    [InlineData(Key.Delete, KeyModifiers.None, true, null)]         // nor fn+Delete in Finder
    [InlineData(Key.Back, KeyModifiers.None, true, null)]           // Backspace goes up
    [InlineData(Key.Back, KeyModifiers.Control, false, null)]
    public void EachSystemHasItsOwn(Key key, KeyModifiers modifiers, bool mac, string? expected) =>
        Assert.Equal(expected, DeleteKeys.Of(key, modifiers, mac)?.ToString());
}
