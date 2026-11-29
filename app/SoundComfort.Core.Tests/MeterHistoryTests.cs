// Copyright (c) icscodesings. All rights reserved.
using SoundComfort.Core;
using Xunit;

public class MeterHistoryTests
{
    [Fact]
    public void Newest_value_is_last_and_old_points_are_empty()
    {
        var h = new MeterHistory();
        h.Add(-30, -20, 10, 80);
        h.Add(-31, -21, 10, 0);
        var input = h.Series(HistoryRange.Seconds30, MeterHistory.Input);
        Assert.Equal(-31f, input[^1]);
        Assert.Equal(-30f, input[^2]);
        Assert.True(float.IsNaN(input[0]));
        Assert.Equal(2, h.Filled(HistoryRange.Seconds30));
    }

    [Fact]
    public void Longer_ranges_average_ten_and_sixty_refreshes()
    {
        var h = new MeterHistory();
        for (int i = 0; i < 60; i++) h.Add(i < 30 ? -40 : -20, -20, 0, 0);
        var fiveMin = h.Series(HistoryRange.Minutes5, MeterHistory.Input);
        Assert.Equal(6, h.Filled(HistoryRange.Minutes5));
        Assert.Equal(-20f, fiveMin[^1]);
        Assert.Equal(-40f, fiveMin[^4]);
        var halfHour = h.Series(HistoryRange.Minutes30, MeterHistory.Input);
        Assert.Equal(-30f, halfHour[^1], 0.001f);
        Assert.Equal(TimeSpan.FromMinutes(30), MeterHistory.Span(HistoryRange.Minutes30));
    }

    [Fact]
    public void Silence_leaves_gaps()
    {
        var h = new MeterHistory();
        for (int i = 0; i < 10; i++) h.Add(i < 3 ? -30 : float.NaN, float.NaN, float.NaN, float.NaN);
        Assert.True(float.IsNaN(h.Series(HistoryRange.Minutes5, MeterHistory.Input)[^1]));
        h = new MeterHistory();
        for (int i = 0; i < 10; i++) h.Add(i < 6 ? -30 : float.NaN, 0, 0, 0);
        Assert.Equal(-30f, h.Series(HistoryRange.Minutes5, MeterHistory.Input)[^1]);
    }
}
