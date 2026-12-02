using System.Globalization;
using System.Text;

namespace Tekium.Commander.Core.Localization;

/// <summary>
/// Reads gettext .po files: msgctxt (the key), msgid, msgid_plural, msgstr and msgstr[n], continuation lines, the
/// standard escapes, and the <c>#, fuzzy</c> flag (fuzzy entries are ignored, as gettext does). Untranslated entries
/// are skipped so the caller falls back to English.
/// </summary>
internal static class PoParser
{
    public static PoParseResult Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var state = new State();
        int lineNumber = 0;
        foreach (ReadOnlySpan<char> rawLine in text.AsSpan().EnumerateLines())
        {
            lineNumber++;
            ReadOnlySpan<char> line = rawLine.Trim();
            if (line.IsEmpty)
            {
                continue;
            }

            if (line[0] == '#')
            {
                state.Finish();
                if (line.StartsWith("#,") && line.Contains("fuzzy", StringComparison.Ordinal))
                {
                    state.PendingFuzzy = true;
                }

                continue;
            }

            if (line[0] == '"')
            {
                if (state.Field is null || !TryReadString(line, out string? continuation))
                {
                    return new PoMalformed(lineNumber, "continuation without a field");
                }

                state.Field.Append(continuation);
                continue;
            }

            int space = line.IndexOf(' ');
            if (space < 0 || !TryReadString(line[(space + 1)..].Trim(), out string? value))
            {
                return new PoMalformed(lineNumber, "expected keyword and quoted string");
            }

            ReadOnlySpan<char> keyword = line[..space];
            if (keyword.SequenceEqual("msgctxt") || keyword.SequenceEqual("msgid"))
            {
                if (state.Id is not null)
                {
                    state.Finish();
                }
            }

            if (!state.Accept(keyword, value))
            {
                return new PoMalformed(lineNumber, "unknown keyword or plural index");
            }
        }

        state.Finish();
        return new PoCatalog(state.Language, state.Rule ?? PluralRule.Germanic, state.Entries);
    }

    private static bool TryReadString(ReadOnlySpan<char> quoted, out string? value)
    {
        value = null;
        if (quoted.Length < 2 || quoted[0] != '"' || quoted[^1] != '"')
        {
            return false;
        }

        ReadOnlySpan<char> body = quoted[1..^1];
        var builder = new StringBuilder(body.Length);
        for (int i = 0; i < body.Length; i++)
        {
            char c = body[i];
            if (c == '"')
            {
                return false;
            }

            if (c != '\\')
            {
                builder.Append(c);
                continue;
            }

            if (++i >= body.Length)
            {
                return false;
            }

            builder.Append(body[i] switch
            {
                'n' => '\n',
                't' => '\t',
                'r' => '\r',
                '"' => '"',
                '\\' => '\\',
                _ => body[i],
            });
        }

        value = builder.ToString();
        return true;
    }

    private sealed class State
    {
        private readonly SortedDictionary<int, StringBuilder> _translations = [];
        private StringBuilder? _context;
        private StringBuilder? _plural;
        private bool _fuzzy;

        public Dictionary<string, PoEntry> Entries { get; } = new(StringComparer.Ordinal);

        public bool PendingFuzzy { get; set; }

        public StringBuilder? Id { get; private set; }

        public StringBuilder? Field { get; private set; }

        public string? Language { get; private set; }

        public PluralRule? Rule { get; private set; }

        public bool Accept(ReadOnlySpan<char> keyword, string? value)
        {
            var text = new StringBuilder(value);
            if (keyword.SequenceEqual("msgctxt"))
            {
                Begin();
                _context = text;
            }
            else if (keyword.SequenceEqual("msgid"))
            {
                if (_context is null)
                {
                    Begin();
                }

                Id = text;
            }
            else if (keyword.SequenceEqual("msgid_plural"))
            {
                _plural = text;
            }
            else if (keyword.SequenceEqual("msgstr"))
            {
                _translations[0] = text;
            }
            else if (keyword.StartsWith("msgstr[") && keyword[^1] == ']'
                && int.TryParse(keyword[7..^1], NumberStyles.None, CultureInfo.InvariantCulture, out int index))
            {
                _translations[index] = text;
            }
            else
            {
                return false;
            }

            Field = text;
            return true;
        }

        public void Finish()
        {
            if (Id is null)
            {
                return;
            }

            string id = Id.ToString();
            if (_context is null && id.Length == 0)
            {
                ReadHeader(_translations.TryGetValue(0, out StringBuilder? header) ? header.ToString() : string.Empty);
            }
            else if (!_fuzzy)
            {
                string[] translations = [.. _translations.Values.Select(t => t.ToString())];
                bool translated = translations.Length > 0 && Array.TrueForAll(translations, t => t.Length > 0);
                if (translated)
                {
                    string key = _context?.ToString() ?? id;
                    Entries[key] = new PoEntry(key, id, _plural?.ToString(), translations);
                }
            }

            Reset();
        }

        private void Begin()
        {
            _fuzzy = PendingFuzzy;
            PendingFuzzy = false;
        }

        private void Reset()
        {
            Id = null;
            Field = null;
            _context = null;
            _plural = null;
            _fuzzy = false;
            _translations.Clear();
        }

        private void ReadHeader(string header)
        {
            foreach (ReadOnlySpan<char> line in header.AsSpan().EnumerateLines())
            {
                if (line.StartsWith("Language:"))
                {
                    Language = line[9..].Trim().ToString();
                }
                else if (line.StartsWith("Plural-Forms:") && PluralRule.TryParse(line[13..].Trim().ToString(), out PluralRule? rule))
                {
                    Rule = rule;
                }
            }
        }
    }
}
