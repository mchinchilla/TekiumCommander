using System.Text;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.DocxViewer;

/// <summary>
/// One paragraph's text as it is read, merged into as few runs as the formatting allows (Word splits text into runs at
/// every edit, spell check and revision), plus the pictures and text boxes anchored in it.
/// </summary>
/// <param name="baseRun">What its runs look like before their own formatting: defaults and paragraph style.</param>
internal sealed class ParagraphBuilder(RunProperties baseRun)
{
    private readonly List<DocumentRun> _runs = [];
    private readonly StringBuilder _text = new();
    private RunFormat _format;

    /// <summary>What its runs look like before their own formatting.</summary>
    public RunProperties BaseRun { get; set; } = baseRun;

    /// <summary>Pictures and text boxes anchored in the paragraph: shown after it, as the reflowed view cannot float them.</summary>
    public List<DocumentBlock> Anchored { get; } = [];

    public void Append(string text, RunProperties properties, string? link)
    {
        if (text.Length == 0)
        {
            return;
        }

        var format = new RunFormat(properties.Style, properties.Size ?? 0, properties.ResolvedColor, link);
        if (_text.Length > 0 && format != _format)
        {
            Flush();
        }

        _format = format;
        _text.Append(text);
    }

    /// <summary>The runs; the builder is spent.</summary>
    public List<DocumentRun> Finish()
    {
        Flush();
        return _runs;
    }

    private void Flush()
    {
        if (_text.Length == 0)
        {
            return;
        }

        _runs.Add(new DocumentRun(_text.ToString(), _format.Style, _format.Size, _format.Color) { Link = _format.Link });
        _text.Clear();
    }
}
