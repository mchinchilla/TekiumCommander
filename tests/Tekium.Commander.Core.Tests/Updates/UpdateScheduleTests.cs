using Tekium.Commander.Core.Updates;
using Xunit;

namespace Tekium.Commander.Core.Tests.Updates;

/// <summary>When the automatic check runs (docs/adr/0032): at most once a day, however often the app starts.</summary>
public sealed class UpdateScheduleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void NeverCheckedIsDue() => Assert.True(UpdateSchedule.IsDue(null, Now));

    [Fact]
    public void CheckedAnHourAgoIsNotDue() => Assert.False(UpdateSchedule.IsDue(Now.AddHours(-1), Now));

    [Fact]
    public void CheckedADayAgoIsDue() => Assert.True(UpdateSchedule.IsDue(Now.AddDays(-1), Now));

    [Fact]
    public void ACheckInTheFutureIsDue() =>
        // The clock was moved back, or the file was copied from another machine: waiting could mean never checking.
        Assert.True(UpdateSchedule.IsDue(Now.AddHours(2), Now));

    [Theory]
    [InlineData("2026-12-02T10:00:00.0000000+00:00", true)]
    [InlineData("not a date", false)]
    [InlineData("", false)]
    public void TheLastCheckIsReadOnlyInItsOwnFormat(string text, bool read) =>
        Assert.Equal(read, UpdateSchedule.TryParse(text, out _));

    [Fact]
    public void WhatIsWrittenReadsBack()
    {
        Assert.True(UpdateSchedule.TryParse(UpdateSchedule.Format(Now), out DateTimeOffset read));
        Assert.Equal(Now, read);
    }
}
