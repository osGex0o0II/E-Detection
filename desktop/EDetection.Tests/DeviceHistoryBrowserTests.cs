using EDetection.Desktop.Services;
using EDetection.Domain;
using Xunit;

namespace EDetection.Tests;

public class DeviceHistoryBrowserTests
{
    private static DeviceDay Day(int offset, string device = "TM1", bool complete = true, params string[] issues) =>
        new(device, new DateOnly(2026, 1, 1).AddDays(offset), issues, complete, null, null, ["Ua"]);

    [Fact]
    public void SearchIncludesRecordsBeyondFirstHundredAndClampsPages()
    {
        var browser = new DeviceHistoryBrowser(DeviceTimeline.Review(
            Enumerable.Range(0, 101).Select(i => Day(i))).OrderByDescending(r => r.Day.Date));
        var last = browser.Search("", HistoryFilter.All, 99);
        Assert.Equal(5, last.Number);
        Assert.Equal("2026-01-01", Assert.Single(last.Items).Date);
        var match = browser.Search(" 2026-01-01 ", HistoryFilter.Normal, 5);
        Assert.Equal(1, match.Number);
        Assert.Equal(1, match.Matches);
        Assert.Empty(browser.Search("missing", HistoryFilter.All, 0).Items);
    }

    [Fact]
    public void WeekUsesCalendarDaysForOneDeviceEvenWhenFiltered()
    {
        var browser = new DeviceHistoryBrowser(DeviceTimeline.Review([
            Day(0), Day(1, "TM2"), Day(2, "tm1", false, "离线"), Day(3, complete: false), Day(6)
        ]));
        var row = Assert.Single(browser.Search("tm1", HistoryFilter.Recovered, 1).Items);
        Assert.Equal("○ – ● △ – – ◇", row.Week);
        Assert.Contains("01-02 无记录", row.WeekDescription);
        Assert.Equal(2, browser.Search("", HistoryFilter.Incomplete, 1).Matches);
        Assert.Equal(1, browser.Search("离线", HistoryFilter.Issues, 1).Matches);
        Assert.Equal(1, browser.Search("TM1", HistoryFilter.Normal, 1).Matches);
    }
}
