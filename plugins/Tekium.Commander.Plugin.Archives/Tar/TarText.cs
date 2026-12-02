using System.Text;
using System.Text.Unicode;

namespace Tekium.Commander.Plugin.Archives.Tar;

/// <summary>
/// Names in a tar header are bytes: UTF-8 when they are valid UTF-8 (what current tools write), Latin-1 otherwise,
/// so an old archive still lists every entry under some name.
/// </summary>
internal static class TarText
{
    /// <summary>The bytes up to the first NUL.</summary>
    public static ReadOnlySpan<byte> Field(ReadOnlySpan<byte> field)
    {
        int end = field.IndexOf((byte)0);
        return end < 0 ? field : field[..end];
    }

    public static string Decode(ReadOnlySpan<byte> bytes) =>
        Utf8.IsValid(bytes) ? Encoding.UTF8.GetString(bytes) : Encoding.Latin1.GetString(bytes);
}
