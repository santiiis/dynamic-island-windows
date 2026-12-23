using System.Globalization;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class SleepTimerTests
{
    private static readonly DateTime T0 = new(2026, 12, 7, 23, 0, 0);

    [Fact]
    public void ByTheClock_WarnsAMinuteBeforeOnceAndActsAtTheTime()
    {
        var s = new SleepTimer();
        s.Start(TimeSpan.FromMinutes(30), T0);
        Assert.True(s.Active);
        Assert.Equal(SleepTimer.Step.None, s.Tick(T0.AddMinutes(28), null, null));
        Assert.Equal(SleepTimer.Step.Warn, s.Tick(T0.AddMinutes(29).AddSeconds(1), null, null));
        Assert.Equal(SleepTimer.Step.None, s.Tick(T0.AddMinutes(29).AddSeconds(30), null, null));
        Assert.Equal(SleepTimer.Step.Act, s.Tick(T0.AddMinutes(30), null, null));
        Assert.False(s.Active);
        Assert.Equal(SleepTimer.Step.None, s.Tick(T0.AddMinutes(31), null, null));
    }

    [Fact]
    public void TenMinutesMore_WarnsAgainBeforeTheNewTime()
    {
        var s = new SleepTimer();
        s.Start(TimeSpan.FromMinutes(15), T0);
        Assert.Equal(SleepTimer.Step.Warn, s.Tick(T0.AddMinutes(14.5), null, null));
        s.More(TimeSpan.FromMinutes(10), T0.AddMinutes(14.5), null);
        Assert.Equal(T0.AddMinutes(25), s.Until);
        Assert.Equal(SleepTimer.Step.None, s.Tick(T0.AddMinutes(15), null, null));
        Assert.Equal(SleepTimer.Step.Warn, s.Tick(T0.AddMinutes(24.5), null, null));
        Assert.Equal(SleepTimer.Step.Act, s.Tick(T0.AddMinutes(25), null, null));
    }

    [Fact]
    public void ThePcSleptPastTheTime_NothingIsDoneOnWaking()
    {
        var s = new SleepTimer();
        s.Start(TimeSpan.FromMinutes(15), T0);
        Assert.Equal(SleepTimer.Step.Missed, s.Tick(T0.AddHours(8), null, null));
        Assert.False(s.Active);
    }

    [Fact]
    public void TillTheEndOfTheTrack_ActsAtItsLastSecond()
    {
        var s = new SleepTimer();
        s.StartTrack("song", T0);
        Assert.Equal(SleepTimer.Step.None, s.Tick(T0, "song", TimeSpan.FromSeconds(150)));
        Assert.Equal(SleepTimer.Step.Warn, s.Tick(T0.AddSeconds(100), "song", TimeSpan.FromSeconds(50)));
        Assert.Equal(SleepTimer.Step.None, s.Tick(T0.AddSeconds(120), "song", TimeSpan.FromSeconds(30)));
        Assert.Equal(SleepTimer.Step.Act, s.Tick(T0.AddSeconds(149), "song", TimeSpan.FromSeconds(1.2)));
        Assert.False(s.Active);
    }

    [Fact]
    public void TillTheEndOfTheTrack_AnotherTrackForTwoTicksIsTheEnd_OneTickIsAGlitch()
    {
        var s = new SleepTimer();
        s.StartTrack("song", T0);
        Assert.Equal(SleepTimer.Step.None, s.Tick(T0.AddSeconds(1), null, null));          // the player looked away for a moment
        Assert.Equal(SleepTimer.Step.None, s.Tick(T0.AddSeconds(2), "song", TimeSpan.FromMinutes(3)));
        Assert.Equal(SleepTimer.Step.None, s.Tick(T0.AddSeconds(3), "next song", null));
        Assert.Equal(SleepTimer.Step.Act, s.Tick(T0.AddSeconds(4), "next song", null));
    }

    [Fact]
    public void TillTheEndOfTheTrack_ALongPauseOrAnotherPlayerIsNeverTheEnd()
    {
        var s = new SleepTimer();
        s.StartTrack("app\nsong\nartist", T0);
        Assert.Equal(SleepTimer.Step.None, s.Tick(T0, "app\nsong\nartist", TimeSpan.FromMinutes(8)));
        for (int i = 1; i < 300; i++) Assert.Equal(SleepTimer.Step.None, s.Tick(T0.AddSeconds(i), null, null));   // paused, out of sight
        for (int i = 300; i < 310; i++) Assert.Equal(SleepTimer.Step.None, s.Tick(T0.AddSeconds(i), "browser\nvideo\n", null));
        Assert.True(s.Active);
        Assert.Equal(SleepTimer.Step.None, s.Tick(T0.AddSeconds(311), "app\nnext\nartist", null));
        Assert.Equal(SleepTimer.Step.Act, s.Tick(T0.AddSeconds(312), "app\nnext\nartist", null));
    }

    [Fact]
    public void TillTheEndOfTheTrack_APlayerClosedAsTheTrackEndsIsTheEnd()
    {
        var s = new SleepTimer();
        s.StartTrack("app\nsong\nartist", T0);
        Assert.Equal(SleepTimer.Step.Warn, s.Tick(T0, "app\nsong\nartist", TimeSpan.FromSeconds(4)));   // the last minute
        Assert.Equal(SleepTimer.Step.None, s.Tick(T0.AddSeconds(1), null, null));
        Assert.Equal(SleepTimer.Step.Act, s.Tick(T0.AddSeconds(2), null, null));
    }

    [Fact]
    public void ATimeThatPassedWhileThePcSleptIsMissed()
    {
        var s = new SleepTimer();
        s.Start(TimeSpan.FromMinutes(15), T0);
        Assert.Equal(SleepTimer.Step.Warn, s.Tick(T0.AddMinutes(14).AddSeconds(59), null, null));
        Assert.Equal(SleepTimer.Step.Missed, s.Tick(T0.AddMinutes(15).AddSeconds(30), null, null, asleep: TimeSpan.FromSeconds(30)));
        s.Start(TimeSpan.FromMinutes(15), T0);
        Assert.Equal(SleepTimer.Step.Act, s.Tick(T0.AddMinutes(15).AddSeconds(30), null, null));   // only late, awake: done
    }

    [Fact]
    public void TillTheEndOfTheTrack_APlayerThatDoesNotTellTheTimeIsWaitedFor()
    {
        var s = new SleepTimer();
        s.StartTrack("song", T0);
        for (int i = 1; i < 600; i++) Assert.Equal(SleepTimer.Step.None, s.Tick(T0.AddSeconds(i), "song", null));
        Assert.True(s.Active);
        Assert.Null(s.Left(T0, "song", null));
    }

    [Fact]
    public void MoreAfterTheTrack_BecomesByTheClock()
    {
        var s = new SleepTimer();
        s.StartTrack("song", T0);
        s.More(TimeSpan.FromMinutes(10), T0, TimeSpan.FromSeconds(90));
        Assert.Null(s.Track);
        Assert.Equal(T0.AddSeconds(90).AddMinutes(10), s.Until);
    }

    [Fact]
    public void LeftAndProgress()
    {
        var s = new SleepTimer();
        s.Start(TimeSpan.FromMinutes(20), T0);
        Assert.Equal(TimeSpan.FromMinutes(5), s.Left(T0.AddMinutes(15), null, null));
        Assert.Equal(0.5, s.Progress(T0.AddMinutes(10), null, null, TimeSpan.Zero), 3);
        s.StartTrack("song", T0);
        Assert.Equal(0.75, s.Progress(T0, "song", TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(240)), 3);
        Assert.Equal(-1, s.Progress(T0, "other", TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(240)));
        s.Cancel();
        Assert.False(s.Active);
        Assert.Equal(SleepTimer.Step.None, s.Tick(T0, "song", TimeSpan.Zero));
    }
}

public class DayPlanTests
{
    private static readonly DateTime Evening = new(2026, 12, 7, 21, 0, 0);
    private static readonly DateTime Tomorrow = Evening.Date.AddDays(1);

    private static CalendarService.Event Meeting(DateTime start, string title = "Планёрка", bool allDay = false, bool reminder = false) =>
        new(title, start, allDay, reminder, End: start.AddMinutes(30));

    [Fact]
    public void EarlyMeetingWithNoAlarm_AnAlarmAnHourBefore()
    {
        var offer = DayPlan.Evening(Evening, [Meeting(Tomorrow.AddHours(8.5))], []);
        Assert.Equal("Планёрка", offer?.Meeting.Title);
        Assert.Equal(new TimeSpan(7, 30, 0), offer?.Alarm);
        Assert.Equal(new TimeSpan(8, 10, 0), DayPlan.Evening(Evening, [Meeting(Tomorrow.AddHours(9).AddMinutes(13))], [])?.Alarm);   // to five minutes
    }

    [Fact]
    public void LateAllDayOrReminder_NoOffer()
    {
        Assert.Null(DayPlan.Evening(Evening, [Meeting(Tomorrow.AddHours(11))], []));
        Assert.Null(DayPlan.Evening(Evening, [Meeting(Tomorrow, allDay: true)], []));
        Assert.Null(DayPlan.Evening(Evening, [Meeting(Tomorrow.AddHours(8), reminder: true)], []));
        Assert.Null(DayPlan.Evening(Evening, [Meeting(Evening.AddHours(1))], []));   // tonight's isn't tomorrow's
    }

    [Fact]
    public void AnAlarmThatWakesForIt_NoOffer_TonightsOrALaterOneDoesNot()
    {
        var meeting = Meeting(Tomorrow.AddHours(8.5));
        Assert.Null(DayPlan.Evening(Evening, [meeting], [new Alarm { Time = new(7, 0, 0), Days = AlarmService.Everyday }]));
        Assert.NotNull(DayPlan.Evening(Evening, [meeting], [new Alarm { Time = new(23, 0, 0), Days = AlarmService.Everyday }]));
        Assert.NotNull(DayPlan.Evening(Evening, [meeting], [new Alarm { Time = new(9, 0, 0), Days = AlarmService.Everyday }]));
        Assert.NotNull(DayPlan.Evening(Evening, [meeting], [new Alarm { Time = new(7, 0, 0), Days = AlarmService.Everyday, Enabled = false }]));
    }

    [Fact]
    public void SetOnce_ReusesARungOneTimeAlarm()
    {
        var rung = new Alarm { Time = new(6, 0, 0), Days = 0, Enabled = false, Label = "старый", LastRang = Evening.AddDays(-2) };
        var weekly = new Alarm { Time = new(7, 0, 0), Days = AlarmService.Weekdays };
        var alarms = new List<Alarm> { weekly, rung };
        var a = DayPlan.SetOnce(alarms, new TimeSpan(7, 30, 0), "Планёрка", Evening);
        Assert.Same(rung, a);
        Assert.Equal(2, alarms.Count);
        Assert.True(a.Enabled);
        Assert.Equal(0, a.Days);
        Assert.Equal("Планёрка", a.Label);
        Assert.Equal(Tomorrow.AddHours(7.5), AlarmService.Next(a, Evening));
        DayPlan.SetOnce(alarms, new TimeSpan(8, 0, 0), "Ещё", Evening);
        Assert.Equal(3, alarms.Count);
    }

    [Fact]
    public void SetOnce_KeepsAnAlarmTheUserTurnedOff_AndNeverMakesAFifth()
    {
        var off = new Alarm { Time = new(6, 0, 0), Days = 0, Enabled = false, Label = "мой" };
        var alarms = new List<Alarm> { off, new() { Days = AlarmService.Weekdays }, new() { Days = AlarmService.Weekend } };
        Assert.NotSame(off, DayPlan.SetOnce(alarms, new TimeSpan(7, 30, 0), "Планёрка", Evening));
        Assert.Equal("мой", off.Label);
        Assert.False(off.Enabled);
        Assert.Equal(4, alarms.Count);
        Assert.Null(DayPlan.SetOnce(alarms, new TimeSpan(8, 0, 0), "Ещё", Evening));
        Assert.Equal(4, alarms.Count);
        Assert.NotNull(DayPlan.SetOnce(alarms, new TimeSpan(7, 30, 0), "Та же", Evening));   // the same time: that one
        Assert.Equal(4, alarms.Count);
    }

    [Fact]
    public void Morning_WithoutWeather_TheDateAndTodaysFirstMeeting()
    {
        var now = new DateTime(2026, 12, 7, 8, 0, 0);
        var ru = CultureInfo.GetCultureInfo("ru-RU");
        var (title, text, first) = DayPlan.Morning(now, null,
            [
                Meeting(now.AddHours(-1)),                    // over
                Meeting(now.Date, "Весь день", allDay: true),
                Meeting(now.AddHours(3), "Обед"),
                Meeting(now.AddHours(1), "Созвон"),
                Meeting(now.AddDays(1), "Завтра"),
            ], ru);
        Assert.Equal("Доброе утро", title);
        Assert.Equal(now.ToString("dddd, d MMMM", ru), text);
        Assert.Equal("Созвон", first?.Title);
    }
}

public class AudioOutputsTests
{
    private static AudioOutputs.Output O(string id, bool on = false) => new(id, id, false, on);

    [Fact]
    public void Next_TheOtherOneAndRoundTheList()
    {
        Assert.Equal("b", AudioOutputs.Next([O("a", true), O("b")])?.Id);
        Assert.Equal("a", AudioOutputs.Next([O("a"), O("b", true)])?.Id);
        Assert.Equal("c", AudioOutputs.Next([O("a"), O("b", true), O("c")])?.Id);
        Assert.Equal("a", AudioOutputs.Next([O("a"), O("b"), O("c", true)])?.Id);
        Assert.Equal("a", AudioOutputs.Next([O("a"), O("b")])?.Id);   // none playing (just unplugged): the first
        Assert.Null(AudioOutputs.Next([O("a", true)]));
        Assert.Null(AudioOutputs.Next([]));
    }
}
