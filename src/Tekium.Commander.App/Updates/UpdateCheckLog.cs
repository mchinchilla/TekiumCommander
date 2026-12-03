using System.Diagnostics;
using Tekium.Commander.Core.Updates;

namespace Tekium.Commander.App.Updates;

/// <summary>
/// When updates were last looked for, in its own file in the data folder (docs/adr/0032): a daily write never
/// rewrites the user's settings.json. A file that is missing, unreadable or not a time means "never": the next check
/// is due, which is the safe side.
/// </summary>
/// <param name="path">The file.</param>
internal sealed class UpdateCheckLog(string path)
{
    public string Path => path;

    public DateTimeOffset? LastCheck()
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return UpdateSchedule.TryParse(File.ReadAllText(path).Trim(), out DateTimeOffset last) ? last : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Not swallowed: logged, and "never" makes the check due, which is what a lost record should mean.
            Trace.TraceWarning("updates: {0} unreadable: {1}", path, exception.Message);
            return null;
        }
    }

    /// <summary>Records a check; a failed write is logged and costs one extra check tomorrow at most.</summary>
    public void Record(DateTimeOffset time)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllText(path, UpdateSchedule.Format(time));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("updates: {0} not written: {1}", path, exception.Message);
        }
    }
}
