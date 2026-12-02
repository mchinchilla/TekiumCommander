namespace Tekium.Commander.Core.Localization;

/// <summary>One translated message.</summary>
/// <param name="Key">The <c>msgctxt</c>: stable key, never shown.</param>
/// <param name="Source">English text (<c>msgid</c>).</param>
/// <param name="SourcePlural">English plural (<c>msgid_plural</c>), or null.</param>
/// <param name="Translations"><c>msgstr</c>, or <c>msgstr[0..n]</c> for plurals.</param>
internal readonly record struct PoEntry(string Key, string Source, string? SourcePlural, string[] Translations);
