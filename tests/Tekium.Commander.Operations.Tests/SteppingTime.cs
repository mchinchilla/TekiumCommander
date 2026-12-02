namespace Tekium.Commander.Operations.Tests;

/// <summary>A clock that moves one second per reading: every throttled progress tick reports.</summary>
internal sealed class SteppingTime : TimeProvider
{
    private long _now;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Interlocked.Add(ref _now, TimeSpan.TicksPerSecond);
}
