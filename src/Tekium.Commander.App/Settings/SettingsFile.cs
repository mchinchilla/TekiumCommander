using System.Diagnostics;
using Tekium.Commander.Core.Settings;

namespace Tekium.Commander.App.Settings;

/// <summary>
/// settings.json in the user's data folder, never next to the executable (docs/adr/0025 §2, 0028). Every expected I/O
/// outcome is a result. A write goes to a temporary file in the same folder and is renamed over the old one, so a crash
/// leaves the old file or the new one, never half of either. A file that did not parse is kept as settings.json.bad
/// the first time it is replaced: the user's hand edit is not lost.
/// </summary>
/// <param name="path">The settings file.</param>
internal sealed class SettingsFile(string path)
{
    private bool _keepAside;

    public string Path => path;

    public SettingsRead Read()
    {
        // The usual case at startup is no file: a stat, not an exception, on the path to the first frame.
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            return new SettingsMissing();
        }

        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return new SettingsMissing();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new SettingsUnreadable(exception.Message);
        }

        // An expression, not a statement: only switch expressions are checked for exhaustiveness (invariant 14).
        // The cases are a class and a struct, so the compiler also asks for null (a default union): a codec bug.
        SettingsParseResult parsed = SettingsCodec.Parse(text);
#pragma warning disable CA1508 // Its flow analysis predates unions: a malformed file does take the second arm.
        SettingsRead read = parsed switch
        {
            AppSettings settings => settings,
            SettingsMalformed malformed => Malformed(malformed),
            null => throw new InvalidOperationException("The codec returned no result."),
        };
#pragma warning restore CA1508
        return read;
    }

    /// <summary>The user's settings; anything but a good file means the defaults, and only a bad one is logged.</summary>
    public AppSettings ReadOrDefaults()
    {
#pragma warning disable CA1508 // Its flow analysis predates unions: every arm is reachable.
        return Read() switch
        {
            AppSettings found => found,
            SettingsMissing => AppSettings.Default,
            SettingsUnreadable unreadable => Logged("unreadable", unreadable.Reason),
            SettingsMalformed malformed => Logged("malformed", malformed.Reason),
            null => throw new InvalidOperationException("Reading settings returned no result."),
        };
#pragma warning restore CA1508
    }

    public SettingsWrite Write(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string temporary = path + ".tmp";
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            if (_keepAside && File.Exists(path))
            {
                File.Move(path, path + ".bad", overwrite: true);
            }

            _keepAside = false;
            File.WriteAllText(temporary, SettingsCodec.Write(settings));
            File.Move(temporary, path, overwrite: true);
            return new SettingsSaved();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            TryDelete(temporary);
            return new SettingsNotSaved(exception.Message);
        }
    }

    private AppSettings Logged(string what, string reason)
    {
        Trace.TraceWarning("settings: {0} is {1}, defaults used: {2}", path, what, reason);
        return AppSettings.Default;
    }

    private SettingsMalformed Malformed(SettingsMalformed malformed)
    {
        _keepAside = true;
        return malformed;
    }

    /// <summary>Best effort: a temporary that cannot be removed is overwritten by the next save.</summary>
    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("settings: could not remove {0}: {1}", file, exception.Message);
        }
    }
}
