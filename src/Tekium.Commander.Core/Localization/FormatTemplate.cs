namespace Tekium.Commander.Core.Localization;

/// <summary>
/// Checks .NET composite format strings in catalogs (<c>{0} files</c>). A translation that would throw in
/// <see cref="string.Format(IFormatProvider, string, object)"/> is rejected at load instead of crashing at runtime.
/// </summary>
internal static class FormatTemplate
{
    /// <summary>Number of arguments the template reads (highest index + 1), if the template is well formed.</summary>
    public static bool TryCountArguments(string template, out int count)
    {
        ArgumentNullException.ThrowIfNull(template);
        count = 0;
        int i = 0;
        while (i < template.Length)
        {
            char c = template[i];
            if (c == '}')
            {
                if (i + 1 < template.Length && template[i + 1] == '}')
                {
                    i += 2;
                    continue;
                }

                return false;
            }

            if (c != '{')
            {
                i++;
                continue;
            }

            if (i + 1 < template.Length && template[i + 1] == '{')
            {
                i += 2;
                continue;
            }

            i++;
            int start = i;
            int index = 0;
            while (i < template.Length && char.IsAsciiDigit(template[i]))
            {
                index = (index * 10) + (template[i] - '0');
                i++;
            }

            if (i == start)
            {
                return false;
            }

            int relative = template.AsSpan(i).IndexOf('}');
            int close = relative < 0 ? -1 : i + relative;
            if (close < 0 || template.AsSpan(i, close - i).IndexOf('{') >= 0)
            {
                return false;
            }

            ReadOnlySpan<char> rest = template.AsSpan(i, close - i);
            if (rest.Length > 0 && rest[0] != ',' && rest[0] != ':')
            {
                return false;
            }

            count = Math.Max(count, index + 1);
            i = close + 1;
        }

        return true;
    }

    /// <summary>The translation is well formed and reads no argument the source does not provide.</summary>
    public static bool IsCompatible(string source, string translation) =>
        TryCountArguments(source, out int sourceArguments)
        && TryCountArguments(translation, out int translationArguments)
        && translationArguments <= sourceArguments;
}
