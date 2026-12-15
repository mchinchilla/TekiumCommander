namespace Tekium.Commander.Core.Transfers;

/// <summary>
/// How fast an operation moves bytes, and so how long it has left. The first <see cref="WarmUp"/> is an average, with
/// nothing shown; after that, an exponential moving average with a time constant of <see cref="TimeConstant"/>: smooth
/// enough not to jump with every 100 ms report, quick enough to forget the burst a write cache gives at the start
/// (a USB stick takes the first bytes at memory speed) and a stall (a question to the user) within seconds.
/// </summary>
internal sealed class TransferRate
{
    /// <summary>Before this much time of samples, no rate is given: there is too little to go by.</summary>
    public static readonly TimeSpan WarmUp = TimeSpan.FromSeconds(3);

    /// <summary>How long it takes for the average to follow a new rate by about two thirds.</summary>
    public static readonly TimeSpan TimeConstant = TimeSpan.FromSeconds(4);

    /// <summary>Longer than this is no estimate: the rate has fallen to almost nothing.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromDays(100);

    private bool _started;
    private TimeSpan _firstAt;
    private long _firstBytes;
    private TimeSpan _lastAt;
    private long _lastBytes;
    private double _rate;

    /// <summary>Bytes per second, or null during the warm-up or while nothing moves.</summary>
    public double? BytesPerSecond => _started && _lastAt - _firstAt >= WarmUp && _rate > 0 ? _rate : null;

    /// <summary>One report: <paramref name="bytesDone"/> so far, <paramref name="at"/> into the operation.</summary>
    public void Sample(TimeSpan at, long bytesDone)
    {
        if (!_started)
        {
            _started = true;
            _firstAt = _lastAt = at;
            _firstBytes = _lastBytes = bytesDone;
            return;
        }

        double seconds = (at - _lastAt).TotalSeconds;
        if (seconds <= 0)
        {
            return;
        }

        if (at - _firstAt <= WarmUp)
        {
            _rate = (bytesDone - _firstBytes) / (at - _firstAt).TotalSeconds;
        }
        else
        {
            double instant = (bytesDone - _lastBytes) / seconds;
            double weight = 1 - Math.Exp(-seconds / TimeConstant.TotalSeconds);
            _rate += weight * (instant - _rate);
        }

        _lastAt = at;
        _lastBytes = bytesDone;
    }

    /// <summary>Time left to reach <paramref name="bytesTotal"/>: zero once there, null with no rate to go by.</summary>
    public TimeSpan? Remaining(long bytesDone, long bytesTotal)
    {
        if (bytesDone >= bytesTotal)
        {
            return TimeSpan.Zero;
        }

        if (BytesPerSecond is not { } perSecond)
        {
            return null;
        }

        double seconds = (bytesTotal - bytesDone) / perSecond;
        return seconds < Longest.TotalSeconds ? TimeSpan.FromSeconds(seconds) : null;
    }
}
