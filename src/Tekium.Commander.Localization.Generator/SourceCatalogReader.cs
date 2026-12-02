using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Tekium.Commander.Localization.Generator;

/// <summary>
/// Minimal reader for the source catalog: msgctxt, msgid and msgid_plural, with continuation lines and escapes.
/// Translations are irrelevant here. Kept separate from Core's runtime parser because generators target
/// netstandard2.0 and cannot reference net11.0 assemblies.
/// </summary>
internal static class SourceCatalogReader
{
    public static List<SourceEntry> Read(string text, List<string> errors)
    {
        var entries = new List<SourceEntry>();
        string? context = null;
        string? id = null;
        string? plural = null;
        int entryLine = 0;
        string? field = null;
        var buffer = new StringBuilder();
        string[] lines = text.Replace("\r\n", "\n").Split('\n');

        void Flush()
        {
            Commit(ref field, buffer, ref context, ref id, ref plural);
            if (id != null && context != null)
            {
                entries.Add(new SourceEntry(context, id, plural, entryLine));
            }
            else if (id != null && id.Length > 0)
            {
                errors.Add("line " + entryLine + ": entry without msgctxt (the key)");
            }

            context = null;
            id = null;
            plural = null;
        }

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            if (line[0] == '"')
            {
                if (field == null || !TryUnquote(line, out string? continuation))
                {
                    errors.Add("line " + (i + 1) + ": malformed continuation");
                    continue;
                }

                buffer.Append(continuation);
                continue;
            }

            int space = line.IndexOf(' ');
            string keyword = space < 0 ? line : line.Substring(0, space);
            if (space < 0 || !TryUnquote(line.Substring(space + 1).Trim(), out string? value))
            {
                errors.Add("line " + (i + 1) + ": expected keyword and quoted string");
                continue;
            }

            if ((keyword == "msgctxt" || (keyword == "msgid" && context == null)) && id != null)
            {
                Flush();
            }

            Commit(ref field, buffer, ref context, ref id, ref plural);
            if (keyword == "msgctxt" || keyword == "msgid")
            {
                entryLine = i + 1;
            }

            field = keyword;
            buffer.Clear().Append(value);
        }

        Flush();
        return entries;
    }

    private static void Commit(ref string? field, StringBuilder buffer, ref string? context, ref string? id, ref string? plural)
    {
        switch (field)
        {
            case "msgctxt":
                context = buffer.ToString();
                break;
            case "msgid":
                id = buffer.ToString();
                break;
            case "msgid_plural":
                plural = buffer.ToString();
                break;
        }

        field = null;
    }

    private static bool TryUnquote(string quoted, [NotNullWhen(true)] out string? value)
    {
        value = null;
        if (quoted.Length < 2 || quoted[0] != '"' || quoted[quoted.Length - 1] != '"')
        {
            return false;
        }

        var builder = new StringBuilder();
        for (int i = 1; i < quoted.Length - 1; i++)
        {
            char c = quoted[i];
            if (c == '\\' && i + 1 < quoted.Length - 1)
            {
                char next = quoted[++i];
                builder.Append(next == 'n' ? '\n' : next == 't' ? '\t' : next);
            }
            else
            {
                builder.Append(c);
            }
        }

        value = builder.ToString();
        return true;
    }
}
