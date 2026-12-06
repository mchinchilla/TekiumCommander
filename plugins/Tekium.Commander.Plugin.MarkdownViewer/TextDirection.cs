using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.MarkdownViewer;

/// <summary>
/// Markdown says nothing of direction: a paragraph whose first letter is Hebrew or Arabic is read right to left, as
/// GitHub shows it (<c>dir="auto"</c>).
/// </summary>
internal static class TextDirection
{
    public static bool IsRightToLeft(IReadOnlyList<DocumentRun> runs)
    {
        foreach (DocumentRun run in runs)
        {
            foreach (char c in run.Text)
            {
                if (c is (>= '\u0590' and <= '\u08FF') or (>= '\uFB1D' and <= '\uFDFF') or (>= '\uFE70' and <= '\uFEFF'))
                {
                    return true;
                }

                if (char.IsLetter(c))
                {
                    return false;
                }
            }
        }

        return false;
    }
}
