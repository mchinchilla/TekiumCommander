namespace Tekium.Commander.FileSystem.Files;

/// <summary>Unix seconds and nanoseconds to and from UTC ticks.</summary>
internal static class UnixTime
{
    public static long ToTicks(long seconds, long nanoseconds) =>
        DateTime.UnixEpoch.Ticks + (seconds * TimeSpan.TicksPerSecond) + (nanoseconds / 100);

    public static (long Seconds, long Nanoseconds) FromTicks(long ticks)
    {
        long sinceEpoch = ticks - DateTime.UnixEpoch.Ticks;
        long seconds = Math.DivRem(sinceEpoch, TimeSpan.TicksPerSecond, out long rest);
        if (rest < 0)
        {
            seconds--;
            rest += TimeSpan.TicksPerSecond;
        }

        return (seconds, rest * 100);
    }
}
