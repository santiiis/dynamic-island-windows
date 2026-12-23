using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class NewYearTests
{
    [Theory]
    [InlineData(2026, 11, 30, false)]
    [InlineData(2026, 12, 1, true)]
    [InlineData(2026, 12, 31, true)]
    [InlineData(2027, 1, 1, true)]
    [InlineData(2027, 1, 14, true)]
    [InlineData(2027, 1, 15, false)]
    [InlineData(2027, 7, 1, false)]
    public void The_season_runs_from_December_to_the_Old_New_Year(int y, int m, int d, bool on) =>
        Assert.Equal(on, NewYear.InSeason(new DateTime(y, m, d)));

    [Fact]
    public void The_switch_can_force_it_either_way()
    {
        var july = new DateTime(2027, 7, 1);
        var december = new DateTime(2026, 12, 5);
        Assert.False(NewYear.On("auto", july));
        Assert.True(NewYear.On(null, december));
        Assert.True(NewYear.On("on", july));
        Assert.False(NewYear.On("off", december));
    }

    [Fact]
    public void Switched_on_early_it_stays_on_through_the_season_and_then_goes()
    {
        Assert.False(NewYear.On("auto", new DateTime(2026, 11, 21)));
        Assert.True(NewYear.On("auto", new DateTime(2026, 11, 21), earlyFor: 2026));
        Assert.True(NewYear.On("auto", new DateTime(2026, 12, 31), earlyFor: 2026));
        Assert.True(NewYear.On("auto", new DateTime(2027, 1, 14), earlyFor: 2026));
        Assert.False(NewYear.On("auto", new DateTime(2027, 1, 15), earlyFor: 2026));
        Assert.False(NewYear.On("auto", new DateTime(2027, 11, 21), earlyFor: 2026));   // a year later: not by itself
        Assert.False(NewYear.On("off", new DateTime(2026, 11, 21), earlyFor: 2026));
    }

    [Fact]
    public void The_offer_comes_once_from_mid_November()
    {
        Assert.False(NewYear.OfferEarly(new DateTime(2026, 11, 14), 0));
        Assert.True(NewYear.OfferEarly(new DateTime(2026, 11, 21), 0));
        Assert.False(NewYear.OfferEarly(new DateTime(2026, 11, 21), 2026));
        Assert.False(NewYear.OfferEarly(new DateTime(2026, 12, 2), 0));
    }

    [Fact]
    public void Fireworks_only_in_the_first_minutes_of_the_year()
    {
        Assert.Equal(2027, NewYear.FireworksYear(new DateTime(2027, 1, 1, 0, 0, 2)));
        Assert.Equal(2027, NewYear.FireworksYear(new DateTime(2027, 1, 1, 0, 4, 59)));
        Assert.Null(NewYear.FireworksYear(new DateTime(2027, 1, 1, 0, 5, 0)));
        Assert.Null(NewYear.FireworksYear(new DateTime(2026, 12, 31, 23, 59, 59)));
    }

    [Fact]
    public void A_gift_a_day_and_missed_ones_wait()
    {
        Assert.Equal([1, 2, 3], NewYear.GiftsWaiting(new DateTime(2026, 12, 3), []));
        Assert.Equal([2], NewYear.GiftsWaiting(new DateTime(2026, 12, 3), [1, 3]));
        Assert.Empty(NewYear.GiftsWaiting(new DateTime(2026, 12, 3), [1, 2, 3]));
        Assert.Empty(NewYear.GiftsWaiting(new DateTime(2027, 1, 2), []));       // after December: nothing more to open
        Assert.Empty(NewYear.GiftsWaiting(new DateTime(2026, 11, 30), []));
    }

    [Fact]
    public void The_season_belongs_to_the_December_it_began_in()
    {
        Assert.Equal(2026, NewYear.SeasonYear(new DateTime(2026, 12, 20)));
        Assert.Equal(2026, NewYear.SeasonYear(new DateTime(2027, 1, 10)));
    }

    [Fact]
    public void Days_to_the_first_gift()
    {
        Assert.Equal(1, NewYear.DaysToDecember(new DateTime(2026, 11, 30)));
        Assert.Equal(0, NewYear.DaysToDecember(new DateTime(2027, 1, 10)));
        Assert.Equal(320, NewYear.DaysToDecember(new DateTime(2027, 1, 15)));
    }

    [Fact]
    public void A_show_that_ends_does_not_forget_the_one_still_on()
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try
            {
                var screen = new System.Windows.Rect(0, 0, 800, 600);
                var preview = new DynamicIsland.Views.FireworksWindow(screen, new System.Windows.Point(400, 40));   // 23:59:58
                var midnight = new DynamicIsland.Views.FireworksWindow(screen, new System.Windows.Point(400, 40));
                preview.Close();
                Assert.Same(midnight, DynamicIsland.Views.FireworksWindow.Current);   // the preview button must still wait
                midnight.Close();
                Assert.Null(DynamicIsland.Views.FireworksWindow.Current);
            }
            catch (Exception e) { error = e; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error != null) throw error;
    }
}
