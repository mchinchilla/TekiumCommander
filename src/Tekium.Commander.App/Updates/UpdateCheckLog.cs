using Tekium.Commander.Core.Updates;

namespace Tekium.Commander.App.Updates;

/// <summary>
/// When updates were last looked for, in its own file in the data folder (docs/adr/0032): a daily write never
/// rewrites the user's settings.json. Every expected I/O outcome is a result; the caller decides what it means.
/// </summary>
/// <param name="path">The file.</param>
internal sealed class UpdateCheckLog(string path)
{
    public string Path => path;

    public LastCheckRead Read()
    {
        // The usual case before the first check: a stat, not an exception.
        if (!File.Exists(path))
        {
            return new NeverChecked();
        }

        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return new NeverChecked();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new LastCheckUnreadable(exception.Message);
        }

        return UpdateSchedule.TryParse(text.Trim(), out DateTimeOffset last) ? new LastChecked(last) : new NeverChecked();
    }

    public LastCheckWrite Record(DateTimeOffset time)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllText(path, UpdateSchedule.Format(time));
            return new LastCheckRecorded();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new LastCheckNotRecorded(exception.Message);
        }
    }
}
