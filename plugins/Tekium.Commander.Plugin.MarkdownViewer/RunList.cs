using System.Text;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.MarkdownViewer;

/// <summary>A paragraph's runs as they are written, joining neighbours with the same formatting into one.</summary>
internal sealed class RunList(uint? color)
{
    private readonly List<DocumentRun> _runs = [];
    private readonly StringBuilder _text = new();
    private RunStyle _style;
    private string? _link;

    public bool IsEmpty => _runs.Count == 0 && _text.Length == 0;

    public void Append(ReadOnlySpan<char> text, RunStyle style, string? link)
    {
        if (text.IsEmpty)
        {
            return;
        }

        if (_text.Length > 0 && (style != _style || !string.Equals(link, _link, StringComparison.Ordinal)))
        {
            Close();
        }

        _style = style;
        _link = link;
        _text.Append(text);
    }

    /// <summary>The runs so far, leading spaces off; the list starts empty again.</summary>
    public DocumentRun[] Take()
    {
        Close();
        if (_runs.Count > 0)
        {
            _runs[0] = _runs[0] with { Text = _runs[0].Text.TrimStart(' ') };
        }

        DocumentRun[] runs = [.. _runs];
        _runs.Clear();
        return runs;
    }

    private void Close()
    {
        if (_text.Length > 0)
        {
            _runs.Add(new DocumentRun(_text.ToString(), _style, 0, color) { Link = _link });
            _text.Clear();
        }
    }
}
